using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace TrayCapture;

/// <summary>
/// Resolves physical screen coordinates against the window list captured at construction.
/// Construct before showing an overlay. No AutomationElement.FromPoint call is used.
/// </summary>
public sealed class TargetResolver
{
    private const int MaximumNodes = 256;
    private const int MaximumDepth = 16;
    private const int TraversalMilliseconds = 120;
    private const int WaitMilliseconds = 180;
    // A broken provider can hang a COM call indefinitely. Never create unlimited workers.
    // A slot is released only when its worker really exits, not when its caller times out.
    private static readonly SemaphoreSlim WorkerSlots = new(2, 2);
    private readonly Rectangle _virtualBounds;
    private readonly List<WindowSnapshot> _windows = new();

    public TargetResolver() : this(SystemInformation.VirtualScreen) { }

    public TargetResolver(Rectangle virtualBounds)
    {
        if (virtualBounds.Width < 2 || virtualBounds.Height < 2)
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        _virtualBounds = virtualBounds;
        uint ownProcess = unchecked((uint)Environment.ProcessId);
        EnumWindows((handle, _) =>
        {
            try
            {
                GetWindowThreadProcessId(handle, out uint processId);
                if (processId == ownProcess || !IsWindowVisible(handle) || IsIconic(handle))
                    return true;
                if (DwmGetWindowAttribute(handle, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;
                Rectangle? bounds = GetVisibleBounds(handle);
                if (bounds is Rectangle rectangle)
                {
                    rectangle = Rectangle.Intersect(rectangle, _virtualBounds);
                    if (rectangle.Width >= 2 && rectangle.Height >= 2)
                        _windows.Add(new WindowSnapshot(handle, rectangle));
                }
            }
            catch (Exception) { /* An unrelated window disappearing must not abort the snapshot. */ }
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>
    /// Returns a screen-space container rectangle, or null when no captured window contains
    /// the point. The UIA wait is bounded to 180 ms; call off the UI thread for responsiveness.
    /// Timeout or unavailable UIA falls back to the captured topmost window/dialog rectangle.
    /// </summary>
    public Rectangle? Resolve(Point screenPoint)
    {
        if (!_virtualBounds.Contains(screenPoint)) return null;
        WindowSnapshot? target = null;
        foreach (WindowSnapshot window in _windows)
        {
            if (window.Bounds.Contains(screenPoint)) { target = window; break; }
        }
        if (target is null) return null;
        Rectangle fallback = target.Bounds;
        if (!WorkerSlots.Wait(0)) return fallback;

        var completion = new TaskCompletionSource<Rectangle?>(TaskCreationOptions.RunContinuationsAsynchronously);
        long started = Stopwatch.GetTimestamp();
        var worker = new Thread(() =>
        {
            try
            {
                // A queued/late worker must not start another provider call after timeout.
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= WaitMilliseconds)
                    completion.TrySetResult(null);
                else
                    completion.TrySetResult(FindContainer(target, screenPoint));
            }
            catch (Exception) { completion.TrySetResult(null); }
            finally { WorkerSlots.Release(); }
        }) { IsBackground = true, Name = "TrayCapture UIA target resolver" };

        try
        {
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
        catch (Exception)
        {
            WorkerSlots.Release();
            return fallback;
        }

        if (!completion.Task.Wait(WaitMilliseconds)) return fallback;
        return completion.Task.GetAwaiter().GetResult() ?? fallback;
    }

    private static Rectangle? FindContainer(WindowSnapshot window, Point point)
    {
        // UIA objects remain entirely on this dedicated STA thread.
        var clock = Stopwatch.StartNew();
        AutomationElement root = AutomationElement.FromHandle(window.Handle);
        TreeWalker walker = TreeWalker.ControlViewWalker;
        var pending = new Stack<(AutomationElement Element, int Depth)>();
        pending.Push((root, 0));
        Rectangle? best = null;
        long bestArea = long.MaxValue;
        int bestDepth = -1;
        int visited = 0;
        while (pending.Count > 0 && visited < MaximumNodes && clock.ElapsedMilliseconds < TraversalMilliseconds)
        {
            var item = pending.Pop();
            visited++;
            try
            {
                AutomationElement.AutomationElementInformation current = item.Element.Current;
                if (current.IsOffscreen) continue;
                Rectangle? physical = ToRectangle(current.BoundingRectangle);
                if (physical is not Rectangle bounds || !bounds.Contains(point)) continue;
                ControlType type = current.ControlType;
                if (IsLeaf(type) || IsButtonLikeClass(current.ClassName)) continue;
                if (IsContainer(type)
                    && bounds.Width >= 24 && bounds.Height >= 18 && window.Bounds.Contains(bounds))
                {
                    long area = (long)bounds.Width * bounds.Height;
                    if (area < bestArea || (area == bestArea && item.Depth > bestDepth))
                    {
                        best = bounds;
                        bestArea = area;
                        bestDepth = item.Depth;
                    }
                }
                if (item.Depth >= MaximumDepth) continue;
                // Enumerate only branches containing the point. Nonmatching children are
                // inspected on pop; sibling enumeration also consumes the node/time budget.
                AutomationElement? child = walker.GetFirstChild(item.Element);
                int enumerated = 0;
                while (child is not null && visited + pending.Count + enumerated < MaximumNodes
                    && clock.ElapsedMilliseconds < TraversalMilliseconds)
                {
                    pending.Push((child, item.Depth + 1));
                    enumerated++;
                    child = walker.GetNextSibling(child);
                }
            }
            catch (Exception) { /* Stale or inaccessible branch; retain the best safe container. */ }
        }
        return best;
    }

    private static bool IsContainer(ControlType type) =>
        type == ControlType.Window || type == ControlType.Pane || type == ControlType.Group;

    private static bool IsLeaf(ControlType type) =>
        type == ControlType.Button || type == ControlType.CheckBox || type == ControlType.ComboBox
        || type == ControlType.Edit || type == ControlType.Hyperlink || type == ControlType.Image
        || type == ControlType.ListItem || type == ControlType.Menu || type == ControlType.MenuBar
        || type == ControlType.MenuItem || type == ControlType.ProgressBar || type == ControlType.RadioButton
        || type == ControlType.ScrollBar || type == ControlType.Separator || type == ControlType.Slider
        || type == ControlType.Spinner || type == ControlType.SplitButton || type == ControlType.StatusBar
        || type == ControlType.TabItem || type == ControlType.Text || type == ControlType.Thumb
        || type == ControlType.ToolTip || type == ControlType.TreeItem || type == ControlType.DataItem;

    private static bool IsButtonLikeClass(string className)
    {
        string name = className.ToLowerInvariant();
        return name.Contains("button", StringComparison.Ordinal)
            || name.Contains("textbox", StringComparison.Ordinal)
            || name.Contains("edit", StringComparison.Ordinal)
            || name.Contains("combobox", StringComparison.Ordinal)
            || name.Contains("listitem", StringComparison.Ordinal)
            || name.Contains("menuitem", StringComparison.Ordinal)
            || name.Contains("textblock", StringComparison.Ordinal)
            || name.Contains("label", StringComparison.Ordinal)
            || name.Contains("hyperlink", StringComparison.Ordinal);
    }

    private static Rectangle? ToRectangle(System.Windows.Rect value)
    {
        if (value.IsEmpty || !double.IsFinite(value.Left) || !double.IsFinite(value.Top)
            || !double.IsFinite(value.Right) || !double.IsFinite(value.Bottom)) return null;
        double left = Math.Floor(value.Left), top = Math.Floor(value.Top);
        double right = Math.Ceiling(value.Right), bottom = Math.Ceiling(value.Bottom);
        if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue
            || right - left > int.MaxValue || bottom - top > int.MaxValue
            || right <= left || bottom <= top) return null;
        return Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
    }

    private static Rectangle? GetVisibleBounds(IntPtr handle)
    {
        int result = DwmGetWindowAttribute(handle, 9, out NativeRect bounds, Marshal.SizeOf<NativeRect>());
        if (result != 0 || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
        {
            if (!GetWindowRect(handle, out bounds)) return null;
        }
        long width = (long)bounds.Right - bounds.Left;
        long height = (long)bounds.Bottom - bounds.Top;
        if (width < 2 || height < 2 || width > int.MaxValue || height > int.MaxValue) return null;
        return new Rectangle(bounds.Left, bounds.Top, (int)width, (int)height);
    }

    private sealed record WindowSnapshot(IntPtr Handle, Rectangle Bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }
    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rectangle);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out NativeRect value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out int value, int size);
}
