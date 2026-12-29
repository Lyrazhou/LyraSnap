using System;
using System.Collections.Generic;
using System.Drawing;
using WF = System.Windows.Forms;

namespace TrayCapture;

/// <summary>编辑独立的设置副本；只有应用回调成功后才返回 OK。</summary>
public sealed class SettingsForm : WF.Form
{
    private readonly AppSettings _initial;
    private readonly Func<Rectangle?> _pickRectangle;
    private readonly Func<AppSettings, string?> _validateAndApply;
    private readonly WF.TabControl _tabs;
    private readonly WF.TabPage _capturePage;
    private readonly WF.TabPage _filesPage;
    private readonly WF.ComboBox _outputDestination;
    private readonly HotkeyEditor _quickHotkey;
    private readonly HotkeyEditor _regionHotkey;
    private readonly WF.ComboBox _mode;
    private readonly WF.ComboBox _monitor;
    private readonly WF.CheckBox _allMonitors;
    private readonly WF.TableLayoutPanel _rectangleFields;
    private readonly WF.NumericUpDown _fixedX;
    private readonly WF.NumericUpDown _fixedY;
    private readonly WF.NumericUpDown _fixedWidth;
    private readonly WF.NumericUpDown _fixedHeight;
    private readonly WF.Button _pickButton;
    private readonly WF.TableLayoutPanel _directoryRow;
    private readonly WF.TextBox _directory;
    private readonly WF.TextBox _template;
    private readonly WF.ComboBox _format;
    private readonly WF.NumericUpDown _jpegQuality;
    private readonly WF.Label _preview;
    private readonly WF.CheckBox _beep;
    private readonly WF.CheckBox _notification;
    private readonly WF.NumericUpDown _notificationSeconds;
    private readonly WF.CheckBox _startWithWindows;
    private readonly WF.Button _saveButton;
    private string? _previewError;
    private bool _saving;

    public AppSettings ResultSettings { get; private set; }

    public SettingsForm(AppSettings current, Func<Rectangle?> pickRectangle,
        Func<AppSettings, string?> validateAndApply)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(pickRectangle);
        ArgumentNullException.ThrowIfNull(validateAndApply);
        _initial = current.Clone();
        ResultSettings = _initial.Clone();
        _pickRectangle = pickRectangle;
        _validateAndApply = validateAndApply;

        SuspendLayout();
        Text = "弦截屏 LyraSnap · 设置 · " + ProductInfo.Version;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        AutoScaleMode = WF.AutoScaleMode.Dpi;
        ClientSize = new Size(800, 740);
        MinimumSize = new Size(760, 700);
        StartPosition = WF.FormStartPosition.CenterScreen;
        FormBorderStyle = WF.FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Icon = SystemIcons.Application;
        BackColor = SystemColors.Window;
        Padding = new WF.Padding(18, 12, 18, 12);

        var root = new WF.TableLayoutPanel
        {
            Dock = WF.DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = WF.Padding.Empty, Padding = WF.Padding.Empty
        };
        root.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 100F));
        root.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));
        root.RowStyles.Add(new WF.RowStyle(WF.SizeType.Percent, 100F));
        root.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));
        Controls.Add(root);
        var header = new WF.TableLayoutPanel
        {
            AutoSize = true, Dock = WF.DockStyle.Top, ColumnCount = 1,
            Margin = new WF.Padding(0, 0, 0, 12)
        };
        header.Controls.Add(new WF.Label
        {
            Text = "按下快捷键，截图保存到文件或剪贴板", AutoSize = true,
            Font = new Font(Font, FontStyle.Bold), Margin = new WF.Padding(0, 0, 0, 5)
        });
        header.Controls.Add(new WF.Label
        {
            Text = "所有设置集中在这里；点击“保存设置”后才会生效。",
            AutoSize = true, ForeColor = SystemColors.GrayText, Margin = WF.Padding.Empty
        });
        root.Controls.Add(header, 0, 0);

        _tabs = new WF.TabControl { Dock = WF.DockStyle.Fill, Margin = WF.Padding.Empty };
        root.Controls.Add(_tabs, 0, 1);
        _capturePage = CreatePage("截图 / 快捷键", out WF.TableLayoutPanel capture);
        _filesPage = CreatePage("文件保存", out WF.TableLayoutPanel files);
        CreatePage("反馈 / 其他", out WF.TableLayoutPanel feedback);

        AddSection(capture, "截图输出");
        _outputDestination = CreateCombo("截图输出");
        _outputDestination.Items.Add(new DestinationItem(ScreenshotDestination.File, "保存到文件（默认）"));
        _outputDestination.Items.Add(new DestinationItem(ScreenshotDestination.Clipboard, "保存到剪贴板（不生成文件）"));
        _outputDestination.SelectedIndex = _initial.OutputDestination == ScreenshotDestination.Clipboard ? 1 : 0;
        AddRow(capture, "输出方式", _outputDestination);
        AddNote(capture, "同时适用于直接截图和区域截图，与托盘菜单共用同一输出状态；保存设置后同步生效。剪贴板模式只复制图片，不生成文件；文件保存参数会保留，切回文件模式可继续使用。无需增加快捷键。");

        AddSection(capture, "全局快捷键");
        _quickHotkey = new HotkeyEditor(_initial.QuickHotkey ?? new HotkeySpec());
        _regionHotkey = new HotkeyEditor(_initial.RegionHotkey ?? new HotkeySpec { Alt = true });
        AddRow(capture, "自动截图", _quickHotkey);
        AddRow(capture, "区域截图", _regionHotkey);
        AddNote(capture, "默认：Ctrl + F12 / Ctrl + Alt + F12。可组合 Ctrl、Alt、Shift、Win 和一个按键；两组不能相同。F12 由专用键盘钩子处理，其他按键在保存时检查系统占用；与其他软件冲突时请更换组合键。");

        AddSection(capture, "自动截图范围");
        _mode = CreateCombo("自动截图范围");
        _mode.Items.Add(new ModeItem(CaptureMode.FullScreen, "整个屏幕"));
        _mode.Items.Add(new ModeItem(CaptureMode.WorkingArea, "工作区（不含任务栏等保留区域）"));
        _mode.Items.Add(new ModeItem(CaptureMode.FixedRectangle, "固定矩形（全局物理像素）"));
        foreach (ModeItem item in _mode.Items)
            if (item.Value == _initial.QuickMode) _mode.SelectedItem = item;
        if (_mode.SelectedIndex < 0) _mode.SelectedIndex = 0;
        AddRow(capture, "截图模式", _mode);

        _monitor = CreateCombo("目标显示器");
        _monitor.Items.Add(new MonitorItem("", "主屏（跟随系统默认）"));
        foreach (WF.Screen screen in WF.Screen.AllScreens)
        {
            Rectangle bounds = screen.Bounds;
            string label = screen.DeviceName + (screen.Primary ? " · 主屏" : "") +
                $" · {bounds.Width} × {bounds.Height}（{bounds.X}, {bounds.Y}）";
            _monitor.Items.Add(new MonitorItem(screen.DeviceName, label));
        }
        _monitor.SelectedIndex = 0;
        if (!string.IsNullOrEmpty(_initial.MonitorDeviceName))
        {
            bool found = false;
            foreach (MonitorItem item in _monitor.Items)
            {
                if (string.Equals(item.DeviceName, _initial.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    _monitor.SelectedItem = item;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                // 保留暂时断开的显示器，避免仅打开设置便静默覆盖原配置。
                var missing = new MonitorItem(_initial.MonitorDeviceName,
                    _initial.MonitorDeviceName + " · 当前未连接（可改选主屏）");
                _monitor.Items.Add(missing);
                _monitor.SelectedItem = missing;
            }
        }
        AddRow(capture, "目标显示器", _monitor);
        _allMonitors = CreateCheck("包含所有显示器（仅“整个屏幕”模式可用）", _initial.AllMonitors);
        AddRow(capture, "多屏截图", _allMonitors);

        _fixedX = CreateNumber("矩形 X", int.MinValue, int.MaxValue, _initial.FixedX);
        _fixedY = CreateNumber("矩形 Y", int.MinValue, int.MaxValue, _initial.FixedY);
        _fixedWidth = CreateNumber("矩形宽度", 1, int.MaxValue,
            _initial.FixedWidth > 0 ? _initial.FixedWidth : 640);
        _fixedHeight = CreateNumber("矩形高度", 1, int.MaxValue,
            _initial.FixedHeight > 0 ? _initial.FixedHeight : 480);
        _rectangleFields = new WF.TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = WF.AutoSizeMode.GrowAndShrink,
            Dock = WF.DockStyle.Top, ColumnCount = 4, RowCount = 2,
            Margin = WF.Padding.Empty
        };
        _rectangleFields.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.AutoSize));
        _rectangleFields.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 50F));
        _rectangleFields.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.AutoSize));
        _rectangleFields.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 50F));
        AddCoordinate("X", _fixedX, 0, 0);
        AddCoordinate("Y", _fixedY, 2, 0);
        AddCoordinate("宽度", _fixedWidth, 0, 1);
        AddCoordinate("高度", _fixedHeight, 2, 1);
        AddRow(capture, "固定矩形", _rectangleFields);
        _pickButton = CreateButton("在屏幕上框选…(&R)");
        _pickButton.Click += PickRectangle;
        AddRow(capture, "选择区域", _pickButton);
        AddNote(capture, "坐标采用整个虚拟桌面的物理像素；左侧或上方显示器的 X、Y 可以为负数。自动截图按所选输出方式保存到文件或复制到剪贴板，不显示选区交互。");
        AddSection(capture, "区域截图操作");
        AddNote(capture, "使用区域快捷键后：单击选择指针下最小的窗体、对话框或面板（不是按钮）；拖拽可画矩形。点击勾选或按 Enter 确认，点击叉号或按 Esc 取消。屏幕框选也由主程序提供的回调完成。");

        AddSection(files, "保存位置");
        _directory = CreateTextBox("保存目录", _initial.SaveDirectory);
        _directoryRow = new WF.TableLayoutPanel
        {
            Dock = WF.DockStyle.Top, AutoSize = true, ColumnCount = 2,
            Margin = WF.Padding.Empty
        };
        _directoryRow.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 100F));
        _directoryRow.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.AutoSize));
        var browse = CreateButton("浏览…(&B)");
        browse.Click += BrowseDirectory;
        _directoryRow.Controls.Add(_directory, 0, 0);
        _directoryRow.Controls.Add(browse, 1, 0);
        AddRow(files, "保存目录", _directoryRow);
        AddNote(files, "文件模式下截图会自动写入此目录。剪贴板模式下本页参数不可编辑且保留原值，不生成文件。设置窗口不会自动打开目录或图片；文件模式的目录可用性由主程序在保存设置时验证。");

        AddSection(files, "文件命名");
        _template = CreateTextBox("文件名模板", _initial.FilenameTemplate);
        AddRow(files, "文件名模板", _template);
        AddNote(files, "可用占位符：{yyyyMMdd}  {HHmmss}  {fff}  {date}  {time}  {seq}  {seq:0000}\n示例：Screenshot_{yyyyMMdd}_{HHmmss}_{fff} 或 截图_{date}_{seq:0000}");
        _preview = new WF.Label
        {
            AutoSize = true, ForeColor = SystemColors.HotTrack,
            Margin = new WF.Padding(3, 6, 3, 8), UseMnemonic = false,
            AccessibleName = "文件名实时预览"
        };
        AddRow(files, "实时预览", _preview);
        WrapToColumn(files, _preview);

        AddSection(files, "图片格式");
        _format = CreateCombo("图片格式");
        _format.Items.Add(new FormatItem(ImageFormatKind.Png, "PNG · 无损，清晰保留文字"));
        _format.Items.Add(new FormatItem(ImageFormatKind.Jpg, "JPG · 有损，适合较小文件"));
        _format.SelectedIndex = _initial.ImageFormat == ImageFormatKind.Jpg ? 1 : 0;
        AddRow(files, "保存格式", _format);
        _jpegQuality = CreateNumber("JPEG 质量", 1, 100, _initial.JpegQuality);
        AddRow(files, "JPEG 质量", NumberWithSuffix(_jpegQuality, "1–100，仅 JPG 可调整"));
        AddNote(files, "文件扩展名由所选格式决定。预览调用实际文件名格式化器；最终命名和目录验证以保存回调为准。");

        AddSection(feedback, "截图完成反馈");
        _beep = CreateCheck("成功截图后播放提示音", _initial.BeepEnabled);
        AddRow(feedback, "声音", _beep);
        _notification = CreateCheck("显示截图成功通知", _initial.NotificationEnabled);
        AddRow(feedback, "通知", _notification);
        _notificationSeconds = CreateNumber("通知持续秒数", 2, 20, _initial.NotificationSeconds);
        AddRow(feedback, "通知时长", NumberWithSuffix(_notificationSeconds, "秒（2–20）"));
        AddNote(feedback, "成功时在主屏右下角显示通知：文件模式显示完整保存路径；剪贴板模式提示图片已复制到剪贴板，不生成文件。不抢占当前窗口焦点，不自动打开文件或目录；关闭通知不影响截图输出。");
        AddSection(feedback, "启动与托盘");
        _startWithWindows = CreateCheck("登录 Windows 后自动启动", _initial.StartWithWindows);
        AddRow(feedback, "开机启动", _startWithWindows);
        AddNote(feedback, "启动项由主程序在应用设置时更新。工具在托盘中运行；取消或关闭设置窗口不会改变现有设置。");

        var footer = new WF.TableLayoutPanel
        {
            Dock = WF.DockStyle.Top, AutoSize = true, ColumnCount = 2,
            Margin = new WF.Padding(0, 12, 0, 0)
        };
        footer.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 100F));
        footer.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.AutoSize));
        var footerNote = new WF.Label
        {
            Text = "保存后生效 · 取消不会修改设置", AutoSize = true,
            ForeColor = SystemColors.GrayText, Anchor = WF.AnchorStyles.Left,
            Margin = new WF.Padding(0, 0, 8, 0)
        };
        footer.Controls.Add(footerNote, 0, 0);
        var buttons = new WF.FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = WF.FlowDirection.LeftToRight,
            WrapContents = false, Margin = WF.Padding.Empty
        };
        _saveButton = CreateButton("保存设置(&S)");
        _saveButton.MinimumSize = new Size(110, 34);
        _saveButton.Click += SaveSettings;
        var cancel = CreateButton("取消(&C)");
        cancel.MinimumSize = new Size(90, 34);
        cancel.DialogResult = WF.DialogResult.Cancel;
        buttons.Controls.Add(_saveButton);
        buttons.Controls.Add(cancel);
        footer.Controls.Add(buttons, 1, 0);
        root.Controls.Add(footer, 0, 2);
        AcceptButton = _saveButton;
        CancelButton = cancel;

        _outputDestination.SelectedIndexChanged += (_, _) => UpdateOutputState();
        _mode.SelectedIndexChanged += (_, _) => UpdateCaptureState();
        _allMonitors.CheckedChanged += (_, _) => UpdateCaptureState();
        _template.TextChanged += (_, _) => UpdatePreview();
        _format.SelectedIndexChanged += (_, _) => { UpdateFormatState(); UpdatePreview(); };
        _notification.CheckedChanged += (_, _) => _notificationSeconds.Enabled = _notification.Checked;
        UpdateCaptureState();
        UpdateOutputState();
        _notificationSeconds.Enabled = _notification.Checked;
        ResumeLayout(true);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // The tab pages scroll; keep the footer reachable on 768p and high-DPI screens.
        Rectangle area = WF.Screen.FromControl(this).WorkingArea;
        int width = Math.Min(Width, Math.Max(360, area.Width - 32));
        int height = Math.Min(Height, Math.Max(300, area.Height - 32));
        MinimumSize = new Size(Math.Min(MinimumSize.Width, width), Math.Min(MinimumSize.Height, height));
        Size = new Size(width, height);
        Location = new Point(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2);
    }

    private WF.TabPage CreatePage(string title, out WF.TableLayoutPanel table)
    {
        var page = new WF.TabPage(title)
        {
            BackColor = SystemColors.Window, Padding = new WF.Padding(12),
            UseVisualStyleBackColor = false
        };
        var scroll = new WF.Panel
        {
            Dock = WF.DockStyle.Fill, AutoScroll = true, Margin = WF.Padding.Empty,
            Padding = new WF.Padding(0, 0, 6, 8), TabStop = false
        };
        table = new WF.TableLayoutPanel
        {
            Dock = WF.DockStyle.Top, AutoSize = true,
            AutoSizeMode = WF.AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 0, Margin = WF.Padding.Empty,
            Padding = new WF.Padding(0, 0, 0, 10)
        };
        table.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Absolute, 110F));
        table.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 100F));
        scroll.Controls.Add(table);
        page.Controls.Add(scroll);
        _tabs.TabPages.Add(page);
        return page;
    }

    private static void AddSection(WF.TableLayoutPanel table, string text)
    {
        int row = table.RowCount++;
        table.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));
        var label = new WF.Label
        {
            Text = text, AutoSize = true, ForeColor = SystemColors.HotTrack,
            Font = new Font(table.Font, FontStyle.Bold),
            Margin = new WF.Padding(3, row == 0 ? 4 : 18, 3, 10)
        };
        table.Controls.Add(label, 0, row);
        table.SetColumnSpan(label, 2);
    }

    private static void AddRow(WF.TableLayoutPanel table, string caption, WF.Control control)
    {
        int row = table.RowCount++;
        table.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));
        var label = new WF.Label
        {
            Text = caption, AutoSize = true, Anchor = WF.AnchorStyles.Left,
            Margin = new WF.Padding(3, 7, 8, 7), UseMnemonic = false
        };
        table.Controls.Add(label, 0, row);
        if (control is not WF.Button) control.Dock = WF.DockStyle.Top;
        control.Margin = new WF.Padding(3, 4, 3, 4);
        table.Controls.Add(control, 1, row);
    }

    private static void AddNote(WF.TableLayoutPanel table, string text)
    {
        var label = new WF.Label
        {
            Text = text, AutoSize = true, ForeColor = SystemColors.GrayText,
            Margin = new WF.Padding(3, 4, 3, 4), UseMnemonic = false
        };
        AddRow(table, "", label);
        WrapToColumn(table, label);
    }

    private static void WrapToColumn(WF.TableLayoutPanel table, WF.Label label)
    {
        // 按实际列宽换行，而非写死高度，适应 DPI、字体和窗口宽度变化。
        void ResizeLabel()
        {
            int width = Math.Max(100, table.ClientSize.Width -
                (int)table.ColumnStyles[0].Width - label.Margin.Horizontal - table.Padding.Horizontal);
            if (label.MaximumSize.Width != width) label.MaximumSize = new Size(width, 0);
        }
        table.SizeChanged += (_, _) => ResizeLabel();
        ResizeLabel();
    }

    private static WF.ComboBox CreateCombo(string name) => new()
    {
        DropDownStyle = WF.ComboBoxStyle.DropDownList, Dock = WF.DockStyle.Top,
        AccessibleName = name, IntegralHeight = true, DropDownWidth = 430
    };

    private static WF.TextBox CreateTextBox(string name, string? text) => new()
    {
        Text = text ?? "", Dock = WF.DockStyle.Top, AccessibleName = name
    };

    private static WF.CheckBox CreateCheck(string text, bool value) => new()
    {
        Text = text, Checked = value, AutoSize = true,
        UseVisualStyleBackColor = true, Margin = new WF.Padding(3, 6, 8, 6)
    };

    private static WF.Button CreateButton(string text) => new()
    {
        Text = text, AutoSize = true, AutoSizeMode = WF.AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(90, 32), Padding = new WF.Padding(10, 3, 10, 3),
        UseVisualStyleBackColor = true, Margin = new WF.Padding(3)
    };

    private static WF.NumericUpDown CreateNumber(string name, decimal minimum, decimal maximum, decimal value) => new()
    {
        Minimum = minimum, Maximum = maximum, Value = Math.Clamp(value, minimum, maximum),
        DecimalPlaces = 0, ThousandsSeparator = false, Width = 125,
        AccessibleName = name, Dock = WF.DockStyle.Top, Margin = new WF.Padding(3)
    };

    private static WF.FlowLayoutPanel NumberWithSuffix(WF.NumericUpDown number, string text)
    {
        number.Dock = WF.DockStyle.None;
        var panel = new WF.FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = WF.AutoSizeMode.GrowAndShrink,
            WrapContents = true, Margin = WF.Padding.Empty
        };
        panel.Controls.Add(number);
        panel.Controls.Add(new WF.Label
        {
            Text = text, AutoSize = true, Margin = new WF.Padding(8, 6, 3, 3),
            ForeColor = SystemColors.GrayText
        });
        return panel;
    }

    private void AddCoordinate(string text, WF.NumericUpDown number, int column, int row)
    {
        _rectangleFields.Controls.Add(new WF.Label
        {
            Text = text, AutoSize = true, Anchor = WF.AnchorStyles.Left,
            Margin = new WF.Padding(3, 5, 8, 5)
        }, column, row);
        _rectangleFields.Controls.Add(number, column + 1, row);
    }

    private ScreenshotDestination SelectedDestination =>
        (_outputDestination.SelectedItem as DestinationItem)?.Value ?? ScreenshotDestination.File;
    private CaptureMode SelectedMode => (_mode.SelectedItem as ModeItem)?.Value ?? CaptureMode.FullScreen;
    private ImageFormatKind SelectedFormat => (_format.SelectedItem as FormatItem)?.Value ?? ImageFormatKind.Png;

    private void UpdateCaptureState()
    {
        bool fullScreen = SelectedMode == CaptureMode.FullScreen;
        bool fixedRectangle = SelectedMode == CaptureMode.FixedRectangle;
        if (!fullScreen && _allMonitors.Checked) _allMonitors.Checked = false;
        _allMonitors.Enabled = fullScreen;
        _monitor.Enabled = !fixedRectangle && !_allMonitors.Checked;
        _rectangleFields.Enabled = fixedRectangle;
        // 无论当前模式如何，都允许框选；成功后自动切换为固定矩形。
        _pickButton.Enabled = true;
    }

    private void UpdateOutputState()
    {
        bool fileOutput = SelectedDestination == ScreenshotDestination.File;
        _directoryRow.Enabled = fileOutput;
        _template.Enabled = fileOutput;
        _format.Enabled = fileOutput;
        UpdateFormatState();
        UpdatePreview();
    }

    private void UpdateFormatState() => _jpegQuality.Enabled =
        SelectedDestination == ScreenshotDestination.File && SelectedFormat == ImageFormatKind.Jpg;

    private void UpdatePreview()
    {
        if (SelectedDestination == ScreenshotDestination.Clipboard)
        {
            _previewError = null;
            _preview.Text = "剪贴板模式：仅复制图片，不生成文件。切回文件模式后恢复文件名预览。";
            _preview.ForeColor = SystemColors.GrayText;
            return;
        }
        try
        {
            string value = FilenameFormatter.Preview(_template.Text, DateTime.Now,
                Math.Max(1, _initial.NextSequence), SelectedFormat);
            _previewError = null;
            _preview.Text = value;
            _preview.ForeColor = SystemColors.HotTrack;
        }
        catch (Exception ex)
        {
            _previewError = ex.Message;
            _preview.Text = "模板预览失败：" + ex.Message;
            _preview.ForeColor = Color.Firebrick;
        }
    }

    private void BrowseDirectory(object? sender, EventArgs e)
    {
        using var dialog = new WF.FolderBrowserDialog
        {
            Description = "选择截图保存目录", UseDescriptionForTitle = true,
            ShowNewFolderButton = true, SelectedPath = _directory.Text.Trim()
        };
        try
        {
            if (dialog.ShowDialog(this) == WF.DialogResult.OK) _directory.Text = dialog.SelectedPath;
        }
        catch (Exception ex) { ShowError("无法选择保存目录：" + ex.Message); }
    }

    private void PickRectangle(object? sender, EventArgs e)
    {
        Rectangle? selected = null;
        string? error = null;
        try
        {
            Hide();
            selected = _pickRectangle();
        }
        catch (Exception ex) { error = "屏幕框选失败：" + ex.Message; }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                Show();
                Activate();
            }
        }
        if (IsDisposed || Disposing) return;
        if (error is not null) { ShowError(error); return; }
        if (!selected.HasValue) return;
        Rectangle rectangle = selected.Value;
        if (rectangle.Width <= 0 || rectangle.Height <= 0)
        {
            ShowError("框选区域的宽度和高度必须大于 0。");
            return;
        }
        _fixedX.Value = rectangle.X;
        _fixedY.Value = rectangle.Y;
        _fixedWidth.Value = rectangle.Width;
        _fixedHeight.Value = rectangle.Height;
        _mode.SelectedIndex = 2;
    }

    private void SaveSettings(object? sender, EventArgs e)
    {
        if (_saving) return;
        if (!_quickHotkey.TryGetValue(out HotkeySpec quick))
        {
            FocusError(_capturePage, _quickHotkey, "请选择自动截图的实际按键，不能只使用修饰键。");
            return;
        }
        if (!_regionHotkey.TryGetValue(out HotkeySpec region))
        {
            FocusError(_capturePage, _regionHotkey, "请选择区域截图的实际按键，不能只使用修饰键。");
            return;
        }
        if (quick.SameAs(region))
        {
            FocusError(_capturePage, _regionHotkey, "自动截图和区域截图不能使用相同的快捷键。");
            return;
        }
        if (SelectedDestination == ScreenshotDestination.File)
        {
            if (string.IsNullOrWhiteSpace(_directory.Text))
            {
                FocusError(_filesPage, _directory, "请填写截图保存目录。");
                return;
            }
            if (string.IsNullOrWhiteSpace(_template.Text))
            {
                FocusError(_filesPage, _template, "请填写文件名模板。");
                return;
            }
            UpdatePreview();
            if (_previewError is not null)
            {
                FocusError(_filesPage, _template, "文件名模板无效：" + _previewError);
                return;
            }
        }

        AppSettings draft = _initial.Clone();
        draft.QuickHotkey = quick;
        draft.RegionHotkey = region;
        draft.OutputDestination = SelectedDestination;
        draft.QuickMode = SelectedMode;
        draft.MonitorDeviceName = (_monitor.SelectedItem as MonitorItem)?.DeviceName ?? "";
        draft.AllMonitors = SelectedMode == CaptureMode.FullScreen && _allMonitors.Checked;
        draft.FixedX = decimal.ToInt32(_fixedX.Value);
        draft.FixedY = decimal.ToInt32(_fixedY.Value);
        draft.FixedWidth = decimal.ToInt32(_fixedWidth.Value);
        draft.FixedHeight = decimal.ToInt32(_fixedHeight.Value);
        // 剪贴板模式保留传入的原始文件参数，不因控件显示或修剪而改变配置。
        if (draft.OutputDestination == ScreenshotDestination.File)
        {
            draft.SaveDirectory = _directory.Text.Trim();
            draft.FilenameTemplate = _template.Text.Trim();
            draft.ImageFormat = SelectedFormat;
            draft.JpegQuality = decimal.ToInt32(_jpegQuality.Value);
        }
        draft.BeepEnabled = _beep.Checked;
        draft.NotificationEnabled = _notification.Checked;
        draft.NotificationSeconds = decimal.ToInt32(_notificationSeconds.Value);
        draft.StartWithWindows = _startWithWindows.Checked;
        // NextSequence 属于运行状态，不在本窗口编辑，保留传入副本的值。
        _saving = true;
        _saveButton.Enabled = false;
        try
        {
            string? error = _validateAndApply(draft);
            if (error is not null) { ShowError(error); return; }
            ResultSettings = draft;
            DialogResult = WF.DialogResult.OK;
            Close();
        }
        catch (Exception ex) { ShowError("无法应用设置：" + ex.Message); }
        finally
        {
            _saving = false;
            if (!_saveButton.IsDisposed) _saveButton.Enabled = true;
        }
    }

    private void FocusError(WF.TabPage page, WF.Control control, string message)
    {
        _tabs.SelectedTab = page;
        control.Focus();
        ShowError(message);
    }

    private void ShowError(string message) => WF.MessageBox.Show(this,
        string.IsNullOrWhiteSpace(message) ? "设置未能应用，请检查后重试。" : message,
        "请检查设置", WF.MessageBoxButtons.OK, WF.MessageBoxIcon.Warning);

    private sealed record DestinationItem(ScreenshotDestination Value, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record ModeItem(CaptureMode Value, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record MonitorItem(string DeviceName, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record FormatItem(ImageFormatKind Value, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record KeyItem(WF.Keys Value, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class HotkeyEditor : WF.FlowLayoutPanel
    {
        private readonly WF.CheckBox _ctrl;
        private readonly WF.CheckBox _alt;
        private readonly WF.CheckBox _shift;
        private readonly WF.CheckBox _win;
        private readonly WF.ComboBox _key;

        public HotkeyEditor(HotkeySpec value)
        {
            AutoSize = true;
            AutoSizeMode = WF.AutoSizeMode.GrowAndShrink;
            WrapContents = true;
            Margin = WF.Padding.Empty;
            _ctrl = CreateCheck("Ctrl", value.Ctrl);
            _alt = CreateCheck("Alt", value.Alt);
            _shift = CreateCheck("Shift", value.Shift);
            _win = CreateCheck("Win", value.Win);
            _key = CreateCombo("快捷键主按键");
            _key.Dock = WF.DockStyle.None;
            _key.Width = 175;
            _key.Margin = new WF.Padding(6, 3, 3, 3);
            var seen = new HashSet<WF.Keys>();
            void AddKey(WF.Keys key, string? label = null)
            {
                if (seen.Add(key)) _key.Items.Add(new KeyItem(key, label ?? key.ToString()));
            }
            for (int i = 0; i < 24; i++) AddKey((WF.Keys)((int)WF.Keys.F1 + i));
            for (int i = 0; i < 26; i++) AddKey((WF.Keys)((int)WF.Keys.A + i));
            for (int i = 0; i < 10; i++) AddKey((WF.Keys)((int)WF.Keys.D0 + i), i.ToString());
            AddKey(WF.Keys.PrintScreen, "PrintScreen（截图键）");
            WF.Keys[] additional =
            {
                WF.Keys.Enter, WF.Keys.Space, WF.Keys.Tab, WF.Keys.Escape,
                WF.Keys.Back, WF.Keys.Delete, WF.Keys.Insert, WF.Keys.Home,
                WF.Keys.End, WF.Keys.PageUp, WF.Keys.PageDown, WF.Keys.Left,
                WF.Keys.Up, WF.Keys.Right, WF.Keys.Down, WF.Keys.Pause,
                WF.Keys.CapsLock, WF.Keys.NumLock, WF.Keys.Scroll,
                WF.Keys.NumPad0, WF.Keys.NumPad1, WF.Keys.NumPad2, WF.Keys.NumPad3,
                WF.Keys.NumPad4, WF.Keys.NumPad5, WF.Keys.NumPad6, WF.Keys.NumPad7,
                WF.Keys.NumPad8, WF.Keys.NumPad9, WF.Keys.Multiply, WF.Keys.Add,
                WF.Keys.Subtract, WF.Keys.Decimal, WF.Keys.Divide, WF.Keys.Separator,
                WF.Keys.OemSemicolon, WF.Keys.Oemplus, WF.Keys.Oemcomma,
                WF.Keys.OemMinus, WF.Keys.OemPeriod, WF.Keys.OemQuestion,
                WF.Keys.Oemtilde, WF.Keys.OemOpenBrackets, WF.Keys.OemPipe,
                WF.Keys.OemCloseBrackets, WF.Keys.OemQuotes, WF.Keys.OemBackslash,
                WF.Keys.Apps, WF.Keys.BrowserBack, WF.Keys.BrowserForward,
                WF.Keys.BrowserRefresh, WF.Keys.BrowserStop, WF.Keys.BrowserSearch,
                WF.Keys.BrowserFavorites, WF.Keys.BrowserHome, WF.Keys.VolumeMute,
                WF.Keys.VolumeDown, WF.Keys.VolumeUp, WF.Keys.MediaNextTrack,
                WF.Keys.MediaPreviousTrack, WF.Keys.MediaStop, WF.Keys.MediaPlayPause,
                WF.Keys.LaunchMail, WF.Keys.SelectMedia, WF.Keys.LaunchApplication1,
                WF.Keys.LaunchApplication2
            };
            foreach (WF.Keys key in additional) AddKey(key);
            if (IsActualKey(value.Key)) AddKey(value.Key);
            foreach (KeyItem item in _key.Items)
                if (item.Value == value.Key) { _key.SelectedItem = item; break; }
            Controls.Add(_ctrl);
            Controls.Add(_alt);
            Controls.Add(_shift);
            Controls.Add(_win);
            Controls.Add(_key);
        }

        public bool TryGetValue(out HotkeySpec value)
        {
            value = new HotkeySpec
            {
                Ctrl = _ctrl.Checked, Alt = _alt.Checked, Shift = _shift.Checked,
                Win = _win.Checked, Key = (_key.SelectedItem as KeyItem)?.Value ?? WF.Keys.None
            };
            return IsActualKey(value.Key);
        }

        private static bool IsActualKey(WF.Keys key)
        {
            if ((key & WF.Keys.Modifiers) != WF.Keys.None) return false;
            return key != WF.Keys.None && key != WF.Keys.ShiftKey && key != WF.Keys.ControlKey &&
                key != WF.Keys.Menu && key != WF.Keys.LShiftKey && key != WF.Keys.RShiftKey &&
                key != WF.Keys.LControlKey && key != WF.Keys.RControlKey &&
                key != WF.Keys.LMenu && key != WF.Keys.RMenu && key != WF.Keys.LWin && key != WF.Keys.RWin;
        }
    }
}
