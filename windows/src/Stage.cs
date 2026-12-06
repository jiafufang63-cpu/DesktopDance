using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DesktopDance;

public sealed class StageHost : IDisposable
{
    readonly double height, size, labelWidth, scale;
    readonly IReadOnlyList<DancerItem> items;
    readonly NativeBitmap buffer;
    readonly NativeBitmap backdrop;
    readonly NativeDrawing drawing;
    Pose[] poses = Array.Empty<Pose>();
    int[] order;
    bool labels;
    int hidden = -1;
    RectD? guide;
    public int Count => items.Count;
    public StageHost(double width, double height, double iconDip, double labelWidth, double pixelsPerDip, IReadOnlyList<DancerItem> items)
    {
        this.height = height; this.size = iconDip;
        this.labelWidth = labelWidth; this.scale = pixelsPerDip; this.items = items;
        buffer = NativeBitmap.Create((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale));
        backdrop = NativeBitmap.Create(buffer.PixelWidth, buffer.PixelHeight);
        drawing = new NativeDrawing(buffer, scale);
        order = new int[items.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
    }
    public void SetCurtain(NativeBitmap? image, NativeColor color)
    {
        using var backgroundDrawing = new NativeDrawing(backdrop);
        backgroundDrawing.Clear(color);
        if (image != null) backgroundDrawing.Image(image, 0, 0, backdrop.PixelWidth, backdrop.PixelHeight);
        Gdi.GdipFlush(backgroundDrawing.Handle, 1);
    }
    public void SetGuide(RectD? rect) => guide = rect;
    public void SetLabelsVisible(bool on, int hiddenIndex) { labels = on; hidden = hiddenIndex; }
    public void Apply(Pose[] value) { poses = value; }
    public NativeBitmap RenderToBitmap()
    {
        buffer.CopyFrom(backdrop);
        Array.Sort(order, (a, b) =>
        {
            double za = a < poses.Length ? poses[a].Z : 0, zb = b < poses.Length ? poses[b].Z : 0;
            int cmp = za.CompareTo(zb);
            return cmp == 0 ? a.CompareTo(b) : cmp;
        });
        foreach (int i in order)
            if (i < poses.Length) drawing.Icon(items[i].Icon, poses[i], size, height, scale, labels && i != hidden ? items[i].Name : "", labelWidth);
        if (guide is RectD r)
        {
            // Native controls use the full-screen stage; retain the portrait guide for shared controller callers.
            Gdi.GdipCreateSolidFill(0x90ffffff, out nint brush);
            try
            {
                foreach (var (x, y, dx, dy) in new[] { (r.MinX, height-r.MaxY, 1, 1), (r.MaxX, height-r.MaxY, -1, 1), (r.MinX, height-r.MinY, 1, -1), (r.MaxX, height-r.MinY, -1, -1) })
                {
                    Gdi.GdipFillRectangle(drawing.Handle, brush, (float)((dx > 0 ? x : x-26)*scale), (float)(y*scale), (float)(26*scale), (float)(2*scale));
                    Gdi.GdipFillRectangle(drawing.Handle, brush, (float)(x*scale), (float)((dy > 0 ? y : y-26)*scale), (float)(2*scale), (float)(26*scale));
                }
            }
            finally { Gdi.GdipDeleteBrush(brush); }
        }
        Gdi.GdipFlush(drawing.Handle, 1);
        return buffer;
    }
    internal void Paint(nint hdc)
    {
        RenderToBitmap();
        buffer.Blit(hdc);
    }
    public void Dispose() { drawing.Dispose(); buffer.Dispose(); backdrop.Dispose(); }
}

public sealed class StageWindow : NativeWindow
{
    public StageHost Host { get; }
    public event Action? Clicked;
    readonly ScreenInfo screen;
    readonly DispatcherTimer repaint;
    bool pinned, disposed;
    public string LayerNote { get; private set; } = "";
    public Msg LayerProblem { get; private set; } = Msg.None;
    public StageWindow(ScreenInfo screen, StageHost host)
    {
        this.screen = screen; Host = host;
        repaint = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher);
        repaint.Tick += (s, e) => { Native.InvalidateRect(Handle, 0, false); };
    }
    public void Open()
    {
        Create("DesktopDance Stage", 0x80000000, 0x08000080, screen.MonX, screen.MonY, screen.MonW, screen.MonH);
        Bottom();
        Native.ShowWindow(Handle, 4);
        Bottom();
        CheckLayer();
        repaint.Start();
        Native.UpdateWindow(Handle);
    }
    void Bottom() => Native.SetWindowPos(Handle, Native.HWND_BOTTOM, screen.MonX, screen.MonY, screen.MonW, screen.MonH, Native.SWP_NOACTIVATE);
    static nint DesktopHost()
    {
        nint host = Native.FindWindow("Progman", null);
        if (host != 0 && Native.FindWindowEx(host, 0, "SHELLDLL_DefView", null) != 0) return host;
        nint w = 0;
        for (int i = 0; i < 200; i++)
        {
            w = Native.FindWindowEx(0, w, "WorkerW", null);
            if (w == 0) break;
            if (Native.FindWindowEx(w, 0, "SHELLDLL_DefView", null) != 0) return w;
        }
        return 0;
    }
    static bool Above(nint a, nint b)
    {
        for (int i = 0; a != 0 && i < 5000; i++)
        {
            a = Native.GetWindow(a, Native.GW_HWNDNEXT);
            if (a == b) return true;
        }
        return false;
    }
    void CheckLayer()
    {
        nint desktop = DesktopHost();
        if (desktop != 0 && Above(desktop, Handle))
        {
            nint prev = Native.GetWindow(desktop, Native.GW_HWNDPREV);
            if (prev != 0 && prev != Handle)
            {
                pinned = true;
                Native.SetWindowPos(Handle, prev, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
            }
        }
        bool ok = desktop != 0 && !Above(desktop, Handle);
        LayerNote = ok ? "在桌面图标之上（正常）" : "无法确认舞台在桌面图标之上";
        if (!ok) LayerProblem = new Msg(LayerNote, "Could not confirm the stage is above desktop icons");
        Log.Write("原生舞台层级：" + LayerNote);
    }
    protected override nint WndProc(uint msg, nint wp, nint lp)
    {
        if (msg == 0x14) return 1;
        if (msg == 0x317 || msg == 0x318) { Host.Paint(wp); return 0; }
        if (msg == 0xf)
        {
            nint dc = Native.BeginPaint(Handle, out var paint);
            try { Host.Paint(dc); }
            finally { Native.EndPaint(Handle, ref paint); }
            Rendered();
            return 0;
        }
        if (msg == 0x201 || msg == 0x204) { Clicked?.Invoke(); return 0; }
        if (msg == Native.WM_MOUSEACTIVATE) return Native.MA_NOACTIVATE;
        if (msg == Native.WM_WINDOWPOSCHANGING && lp != 0 && !pinned)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lp);
            if ((pos.flags & Native.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = Native.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lp, false);
            }
        }
        return base.WndProc(msg, wp, lp);
    }
    public override void Close()
    {
        if (disposed) return;
        disposed = true;
        repaint.Stop();
        base.Close();
        Host.Dispose();
    }
}
