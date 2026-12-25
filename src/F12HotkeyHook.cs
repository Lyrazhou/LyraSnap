using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace TrayCapture;

internal sealed class F12HotkeyHook : IDisposable
{
    private readonly IntPtr _targetWindow;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly HookProc _callback;
    private readonly F12KeyMatcher _matcher = new();
    private F12Binding[] _bindings = Array.Empty<F12Binding>();
    private IntPtr _hook;
    private uint _threadId;
    private volatile bool _stopping;
    private bool _available;

    internal F12HotkeyHook(IntPtr targetWindow)
    {
        _targetWindow = targetWindow;
        _callback = Callback;
        _thread = new Thread(MessageLoop) { IsBackground = true, Name = "弦截屏 F12 快捷键" };
        _thread.Start();
        if (_ready.Wait(1500)) _available = _hook != IntPtr.Zero;
        else { _stopping = true; _available = false; }
    }
    internal bool Bind(int id, uint modifiers)
    {
        if (!_available || _stopping) return false;
        var values = new List<F12Binding>(Volatile.Read(ref _bindings));
        values.RemoveAll(x => x.Id == id);
        values.Add(new F12Binding(id, modifiers));
        Volatile.Write(ref _bindings, values.ToArray());
        return true;
    }
    internal void Clear() => Volatile.Write(ref _bindings, Array.Empty<F12Binding>());

    private void MessageLoop()
    {
        try
        {
            _threadId = GetCurrentThreadId();
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // Ensure the queue exists before disposal can post WM_QUIT.
            _hook = SetWindowsHookEx(13, _callback, GetModuleHandle(null), 0);
            foreach (int key in new[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
                _matcher.Seed(key, (GetAsyncKeyState(key) & 0x8000) != 0);
            _ready.Set();
            if (_hook == IntPtr.Zero || _stopping) return;
            while (GetMessage(out NativeMessage message, IntPtr.Zero, 0, 0) > 0)
            {
                if (_stopping) break;
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        catch (Exception ex) { Platform.Log(ex); _ready.Set(); }
        finally { if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; } }
    }
    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && !_stopping)
        {
            int message = unchecked((int)wParam.ToInt64());
            if (message is 0x0100 or 0x0101 or 0x0104 or 0x0105)
            {
                try
                {
                    KeyboardData data = Marshal.PtrToStructure<KeyboardData>(lParam);
                    bool pressed = message is 0x0100 or 0x0104;
                    var result = _matcher.Process((int)data.VirtualKey, data.ScanCode, data.Flags, pressed, Volatile.Read(ref _bindings));
                    // Never capture, perform I/O, wait or invoke UI code within the hook callback.
                    if (result.TriggerId != 0) PostMessage(_targetWindow, Platform.WmHotkey, new IntPtr(result.TriggerId), IntPtr.Zero);
                    if (result.Consume) return new IntPtr(1);
                }
                catch { /* Keep the rest of the keyboard chain alive on an unexpected event. */ }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }
    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        Clear();
        if (_threadId != 0) PostThreadMessage(_threadId, 0x0012, UIntPtr.Zero, IntPtr.Zero);
        // The callback contains only local state updates and PostMessage, so this normally exits immediately.
        if (_thread.Join(500)) _ready.Dispose();
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardData { public uint VirtualKey, ScanCode, Flags, Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeMessage { public IntPtr Hwnd; public uint Message; public UIntPtr WParam; public IntPtr LParam; public uint Time; public NativePoint Point; public uint Private; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int hookId, HookProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out NativeMessage message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PeekMessage(out NativeMessage message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TranslateMessage(ref NativeMessage message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref NativeMessage message);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostThreadMessage(uint threadId, uint message, UIntPtr wParam, IntPtr lParam);
}
