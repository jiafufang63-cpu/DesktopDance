using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopDance;

internal static partial class Native
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint WindowProc(nint hwnd, uint msg, nint wp, nint lp);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WindowClass
    {
        public uint Size, Style;
        public nint Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu, ClassName;
        public nint SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Paint
    {
        public nint DC;
        public int Erase;
        public RECT Rect;
        public int Restore, IncUpdate;
        public long Reserved1, Reserved2, Reserved3, Reserved4;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NotifyHeader { public nint Window; public nuint Id; public int Code; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct CustomDraw
    {
        public NotifyHeader Header;
        public uint Stage;
        public nint DC;
        public RECT Rect;
        public nuint Item;
        public uint State;
        public nint Parameter;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandle(string? module);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] internal static extern ushort RegisterClassEx(ref WindowClass cls);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] internal static extern nint DefWindowProc(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] internal static extern nint DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] internal static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] internal static extern bool IsDialogMessageW(nint hwnd, ref MSG msg);
    [DllImport("user32.dll")] internal static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] internal static extern bool UpdateWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll")] internal static extern nint BeginPaint(nint hwnd, out Paint paint);
    [DllImport("user32.dll")] internal static extern bool EndPaint(nint hwnd, ref Paint paint);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] internal static extern bool AdjustWindowRectExForDpi(ref RECT rect, uint style, bool menu, uint exStyle, uint dpi);
    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)] internal static extern int DrawText(nint dc, string text, int count, ref RECT rect, uint format);
    [DllImport("user32.dll")] internal static extern int FillRect(nint dc, in RECT rect, nint brush);
    [DllImport("user32.dll")] internal static extern int FrameRect(nint dc, in RECT rect, nint brush);
    [DllImport("user32.dll")] internal static extern bool DrawFocusRect(nint dc, in RECT rect);
    [DllImport("user32.dll")] internal static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32.dll")] internal static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] internal static extern bool PostMessage(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] internal static extern nint SendMessage(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] internal static extern nint SendText(nint hwnd, uint msg, nint wp, string lp);
    [DllImport("user32.dll", EntryPoint = "SetWindowTextW", CharSet = CharSet.Unicode)] internal static extern bool SetWindowText(nint hwnd, string text);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] internal static extern bool EnableWindow(nint hwnd, bool enabled);
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] internal static extern nuint SetTimer(nint hwnd, nuint id, uint milliseconds, nint callback);
    [DllImport("user32.dll")] internal static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] internal static extern nint LoadCursor(nint instance, nint resource);
    [DllImport("user32.dll", EntryPoint = "LoadIconW")] internal static extern nint LoadIcon(nint instance, nint resource);
    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)] internal static extern int MessageBox(nint hwnd, string text, string title, uint flags);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] internal static extern nint CreateFontW(int h, int w, int escape, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string family);
    [DllImport("gdi32.dll")] internal static extern nint CreateDIBSection(nint dc, ref BITMAPINFO info, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll")] internal static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] internal static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] internal static extern nint GetStockObject(int index);
    [DllImport("gdi32.dll")] internal static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] internal static extern uint SetBkColor(nint dc, uint color);
    [DllImport("gdi32.dll")] internal static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] internal static extern uint SetDCBrushColor(nint dc, uint color);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] internal static extern bool BitBlt(nint dest, int x, int y, int w, int h, nint source, int sx, int sy, uint operation);
}

public class NativeWindow
{
    static readonly Dictionary<nint, NativeWindow> windows = new();
    static readonly Native.WindowProc proc = Callback;
    static readonly ushort registered = Register();
    public nint Handle { get; protected set; }
    public event EventHandler? ContentRendered;
    public event Action? DisplayChanged;
    static ushort Register()
    {
        var cls = new Native.WindowClass
        {
            Size = (uint)Marshal.SizeOf<Native.WindowClass>(), ClassName = "DesktopDance.Native",
            Instance = Native.GetModuleHandle(null), Proc = Marshal.GetFunctionPointerForDelegate(proc),
            Cursor = Native.LoadCursor(0, (nint)32512), Background = (nint)6,
            Icon = Native.LoadIcon(Native.GetModuleHandle(null), (nint)32512),
        };
        ushort value = Native.RegisterClassEx(ref cls);
        if (value == 0) throw new System.ComponentModel.Win32Exception();
        return value;
    }
    protected void Create(string title, uint style, uint ex, int x, int y, int w, int h)
    {
        GC.KeepAlive(registered);
        Handle = Native.CreateWindowEx(ex, "DesktopDance.Native", title, style, x, y, w, h, 0, 0, Native.GetModuleHandle(null), 0);
        if (Handle == 0) throw new System.ComponentModel.Win32Exception();
        windows.Add(Handle, this);
    }
    static nint Callback(nint hwnd, uint msg, nint wp, nint lp)
    {
        if (windows.TryGetValue(hwnd, out var window))
        {
            try { return window.WndProc(msg, wp, lp); }
            catch (Exception ex) { Program.OnError(ex); }
        }
        return Native.DefWindowProc(hwnd, msg, wp, lp);
    }
    protected virtual nint WndProc(uint msg, nint wp, nint lp)
    {
        if (msg == 0x10) { Close(); return 0; }
        if (msg == 0x7e || msg == 0x2e0 || (msg == 0x1a && wp == 0x2f)) DisplayChanged?.Invoke();
        return Native.DefWindowProc(Handle, msg, wp, lp);
    }
    protected void Rendered() => ContentRendered?.Invoke(this, EventArgs.Empty);
    public virtual void Close()
    {
        nint h = Handle;
        if (h == 0) return;
        Native.DestroyWindow(h);
        windows.Remove(h);
        Handle = 0;
    }
}

public enum DispatcherPriority { Send, Normal, Loaded }
public enum DispatcherOperationStatus { Pending, Completed }
public sealed class DispatcherOperation
{
    readonly ManualResetEventSlim done = new();
    internal void Complete() => done.Set();
    public DispatcherOperationStatus Wait(TimeSpan timeout) => done.Wait(timeout) ? DispatcherOperationStatus.Completed : DispatcherOperationStatus.Pending;
}

public sealed class Dispatcher : NativeWindow
{
    [ThreadStatic] static Dispatcher? current;
    public static Dispatcher CurrentDispatcher => current ??= new Dispatcher();
    readonly ConcurrentQueue<(Action work, DispatcherOperation op)> work = new();
    readonly Dictionary<nuint, DispatcherTimer> timers = new();
    nuint nextTimer;
    Dispatcher() { Create("", 0, 0x80, 0, 0, 0, 0); }
    public DispatcherOperation BeginInvoke(Action action) => BeginInvoke(DispatcherPriority.Normal, action);
    public DispatcherOperation BeginInvoke(DispatcherPriority priority, Action action)
    {
        var op = new DispatcherOperation();
        work.Enqueue((action, op));
        Native.PostMessage(Handle, 0x800a, 0, 0);
        return op;
    }
    internal nuint AddTimer(DispatcherTimer timer)
    {
        nuint id = ++nextTimer;
        if (Native.SetTimer(Handle, id, (uint)Math.Max(1, timer.Interval.TotalMilliseconds), 0) == 0)
            throw new System.ComponentModel.Win32Exception();
        timers.Add(id, timer);
        return id;
    }
    internal void RemoveTimer(nuint id) { Native.KillTimer(Handle, id); timers.Remove(id); }
    protected override nint WndProc(uint msg, nint wp, nint lp)
    {
        if (msg == 0x800a)
        {
            while (work.TryDequeue(out var item))
                try { item.work(); } finally { item.op.Complete(); }
            return 0;
        }
        if (msg == 0x113)
        {
            if (timers.TryGetValue((nuint)wp, out var timer)) timer.Fire();
            return 0;
        }
        return base.WndProc(msg, wp, lp);
    }
    public void InvokeShutdown() => Close();
}

public sealed class DispatcherTimer
{
    readonly Dispatcher dispatcher;
    nuint id;
    public TimeSpan Interval { get; set; } = TimeSpan.FromMilliseconds(16);
    public event EventHandler? Tick;
    public DispatcherTimer(DispatcherPriority priority, Dispatcher dispatcher) { this.dispatcher = dispatcher; }
    public void Start() { if (id == 0) id = dispatcher.AddTimer(this); }
    public void Stop() { if (id != 0) { dispatcher.RemoveTimer(id); id = 0; } }
    internal void Fire() => Tick?.Invoke(this, EventArgs.Empty);
}

internal static class CompositionTarget
{
    static EventHandler? rendering;
    static DispatcherTimer? timer;
    public static event EventHandler Rendering
    {
        add
        {
            rendering += value;
            if (timer == null)
            {
                timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher);
                timer.Tick += (s, e) => rendering?.Invoke(s, e);
            }
            timer.Start();
        }
        remove { rendering -= value; if (rendering == null) timer?.Stop(); }
    }
}

internal sealed class UiContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.BeginInvoke(() => d(state));
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    // Continuations may post from a pool thread; always use the UI's dispatcher.
    public override SynchronizationContext CreateCopy() => this;
}
