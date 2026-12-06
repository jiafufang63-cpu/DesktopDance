using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DesktopDance;

public readonly struct NativeColor
{
    public readonly uint Argb;
    NativeColor(uint argb) { Argb = argb; }
    public static NativeColor FromRgb(byte r, byte g, byte b) => new(0xff000000u | (uint)(r << 16 | g << 8 | b));
}

internal static class Gdi
{
    [StructLayout(LayoutKind.Sequential)] struct Startup { public uint Version; public nint Callback; public int SuppressThread, SuppressCodecs; }
    [StructLayout(LayoutKind.Sequential)] internal struct PointF { public float X, Y; public PointF(double x, double y) { X = (float)x; Y = (float)y; } }
    [StructLayout(LayoutKind.Sequential)] internal struct RectF { public float X, Y, W, H; }
    [StructLayout(LayoutKind.Sequential)] internal struct BitmapData { public uint Width, Height; public int Stride, Format; public nint Scan, Reserved; }
    static readonly nint token = Init();
    static nint Init()
    {
        var input = new Startup { Version = 1 };
        Check(GdiplusStartup(out nint value, ref input, 0));
        return value;
    }
    public static void Ensure() => GC.KeepAlive(token);
    public static void Check(int code) { if (code != 0) throw new InvalidOperationException("GDI+ status " + code); }
    [DllImport("gdiplus.dll")] static extern int GdiplusStartup(out nint token, ref Startup input, nint output);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, nint scan, out nint image);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] internal static extern int GdipLoadImageFromFile(string path, out nint image);
    [DllImport("gdiplus.dll")] internal static extern int GdipGetImageWidth(nint image, out uint width);
    [DllImport("gdiplus.dll")] internal static extern int GdipGetImageHeight(nint image, out uint height);
    [DllImport("gdiplus.dll")] internal static extern int GdipDisposeImage(nint image);
    [DllImport("gdiplus.dll")] internal static extern int GdipBitmapLockBits(nint image, ref RECT rect, uint flags, int format, out BitmapData data);
    [DllImport("gdiplus.dll")] internal static extern int GdipBitmapUnlockBits(nint image, ref BitmapData data);
    [DllImport("gdiplus.dll")] internal static extern int GdipGetImageGraphicsContext(nint image, out nint graphics);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateFromHDC(nint hdc, out nint graphics);
    [DllImport("gdiplus.dll")] internal static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus.dll")] internal static extern int GdipFlush(nint graphics, int intention);
    [DllImport("gdiplus.dll")] internal static extern int GdipGraphicsClear(nint graphics, uint color);
    [DllImport("gdiplus.dll")] internal static extern int GdipSetInterpolationMode(nint graphics, int mode);
    [DllImport("gdiplus.dll")] internal static extern int GdipDrawImageRectRect(nint g, nint image, float x, float y, float w, float h, float sx, float sy, float sw, float sh, int unit, nint attributes, nint callback, nint data);
    [DllImport("gdiplus.dll")] internal static extern int GdipDrawImagePointsRect(nint g, nint image, [In] PointF[] points, int count, float sx, float sy, float sw, float sh, int unit, nint attributes, nint callback, nint data);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateImageAttributes(out nint attributes);
    [DllImport("gdiplus.dll")] internal static extern int GdipSetImageAttributesColorMatrix(nint attributes, int type, int enable, [In] float[] matrix, nint grayMatrix, int flags);
    [DllImport("gdiplus.dll")] internal static extern int GdipDisposeImageAttributes(nint attributes);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateSolidFill(uint argb, out nint brush);
    [DllImport("gdiplus.dll")] internal static extern int GdipDeleteBrush(nint brush);
    [DllImport("gdiplus.dll")] internal static extern int GdipFillRectangle(nint g, nint brush, float x, float y, float w, float h);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] internal static extern int GdipCreateFontFamilyFromName(string name, nint collection, out nint family);
    [DllImport("gdiplus.dll")] internal static extern int GdipGetGenericFontFamilySansSerif(out nint family);
    [DllImport("gdiplus.dll")] internal static extern int GdipDeleteFontFamily(nint family);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateFont(nint family, float size, int style, int unit, out nint font);
    [DllImport("gdiplus.dll")] internal static extern int GdipDeleteFont(nint font);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] internal static extern int GdipDrawString(nint g, string text, int length, nint font, ref RectF layout, nint format, nint brush);
    [DllImport("gdiplus.dll")] internal static extern int GdipCreateStringFormat(int flags, ushort language, out nint format);
    [DllImport("gdiplus.dll")] internal static extern int GdipSetStringFormatAlign(nint format, int alignment);
    [DllImport("gdiplus.dll")] internal static extern int GdipSetStringFormatTrimming(nint format, int trimming);
    [DllImport("gdiplus.dll")] internal static extern int GdipDeleteStringFormat(nint format);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] internal static extern int GdipSaveImageToFile(nint image, string path, in Guid encoder, nint parameters);
}

public sealed class NativeBitmap : IDisposable
{
    nint dib, oldBitmap, dc;
    internal nint Handle { get; private set; }
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public string Format => "BGRA32";
    internal NativeBitmap(nint value)
    {
        Handle = value;
        Gdi.Check(Gdi.GdipGetImageWidth(value, out uint w));
        Gdi.Check(Gdi.GdipGetImageHeight(value, out uint h));
        PixelWidth = (int)w; PixelHeight = (int)h;
    }
    public static NativeBitmap Create(int w, int h)
    {
        Gdi.Ensure();
        var info = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        nint dib = Native.CreateDIBSection(0, ref info, 0, out nint pixels, 0, 0);
        if (dib == 0) throw new System.ComponentModel.Win32Exception();
        nint dc = Native.CreateCompatibleDC(0);
        if (dc == 0) { Native.DeleteObject(dib); throw new System.ComponentModel.Win32Exception(); }
        nint old = Native.SelectObject(dc, dib);
        try
        {
            Gdi.Check(Gdi.GdipCreateBitmapFromScan0(w, h, w * 4, 0x26200a, pixels, out nint image));
            return new NativeBitmap(image) { dib = dib, oldBitmap = old, dc = dc };
        }
        catch { Native.SelectObject(dc, old); Native.DeleteDC(dc); Native.DeleteObject(dib); throw; }
    }
    public static NativeBitmap Load(string path)
    {
        Gdi.Ensure();
        Gdi.Check(Gdi.GdipLoadImageFromFile(path, out nint image));
        return new NativeBitmap(image);
    }
    public static NativeBitmap FromPixels(int w, int h, byte[] pixels, bool premultiplied)
    {
        // Convert premultiplied shell pixels once; GDI+ owns its copied storage.
        if (premultiplied)
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int a = pixels[i + 3];
                if (a == 0) continue;
                for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, (pixels[i + c] * 255 + a / 2) / a);
            }
        var bitmap = Create(w, h);
        var rect = new RECT { Right = w, Bottom = h }; // GDI+ Rect: X, Y, Width, Height
        Gdi.Check(Gdi.GdipBitmapLockBits(bitmap.Handle, ref rect, 2, 0x26200a, out var data));
        try
        {
            for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * w * 4, data.Scan + y * data.Stride, w * 4);
        }
        finally { Gdi.GdipBitmapUnlockBits(bitmap.Handle, ref data); }
        return bitmap;
    }
    public void Save(string path) => Gdi.Check(Gdi.GdipSaveImageToFile(Handle, path, new Guid("557cf406-1a04-11d3-9a73-0000f81ef32e"), 0));
    internal void CopyFrom(NativeBitmap other) => Native.BitBlt(dc, 0, 0, PixelWidth, PixelHeight, other.dc, 0, 0, 0x00cc0020);
    internal void Blit(nint target) => Native.BitBlt(target, 0, 0, PixelWidth, PixelHeight, dc, 0, 0, 0x00cc0020);
    internal void CaptureWindow(nint window)
    {
        if (!Native.PrintWindow(window, dc, 0)) throw new System.ComponentModel.Win32Exception();
    }
    public void Dispose()
    {
        if (Handle != 0) { Gdi.GdipDisposeImage(Handle); Handle = 0; }
        if (dc != 0) { Native.SelectObject(dc, oldBitmap); Native.DeleteDC(dc); dc = 0; }
        if (dib != 0) { Native.DeleteObject(dib); dib = 0; }
        GC.SuppressFinalize(this);
    }
    ~NativeBitmap() { Dispose(); }
}

internal sealed class NativeDrawing : IDisposable
{
    internal readonly nint Handle;
    readonly nint font, white, shadow, gray, format;
    public NativeDrawing(NativeBitmap bitmap, double scale = 1)
    {
        Gdi.Check(Gdi.GdipGetImageGraphicsContext(bitmap.Handle, out Handle));
        Gdi.GdipSetInterpolationMode(Handle, 5);
        int fontStatus = Gdi.GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out nint family);
        if (fontStatus != 0) fontStatus = Gdi.GdipCreateFontFamilyFromName("Segoe UI", 0, out family);
        if (fontStatus != 0) fontStatus = Gdi.GdipGetGenericFontFamilySansSerif(out family);
        Gdi.Check(fontStatus);
        try { Gdi.Check(Gdi.GdipCreateFont(family, (float)(12 * scale), 0, 2, out font)); }
        finally { Gdi.GdipDeleteFontFamily(family); }
        Gdi.GdipCreateSolidFill(0xffffffff, out white);
        Gdi.GdipCreateSolidFill(0xd0000000, out shadow);
        Gdi.GdipCreateSolidFill(0xff969696, out gray);
        Gdi.GdipCreateStringFormat(0x1000, 0, out format);
        Gdi.GdipSetStringFormatAlign(format, 1);
        Gdi.GdipSetStringFormatTrimming(format, 3);
    }
    public void Clear(NativeColor color) => Gdi.Check(Gdi.GdipGraphicsClear(Handle, color.Argb));
    public void Image(NativeBitmap image, double x, double y, double w, double h) =>
        Gdi.Check(Gdi.GdipDrawImageRectRect(Handle, image.Handle, (float)x, (float)y, (float)w, (float)h, 0, 0, image.PixelWidth, image.PixelHeight, 2, 0, 0, 0));
    public void Icon(NativeBitmap? image, Pose pose, double size, double height, double scale, string name, double labelWidth)
    {
        double alpha = M.Clamp(pose.Alpha, 0, 1);
        if (alpha < 0.005 || !double.IsFinite(pose.P.X + pose.P.Y + pose.Rot + pose.Sx + pose.Sy)) return;
        double x = pose.P.X * scale, y = (height - pose.P.Y) * scale;
        double w = size * pose.Sx * scale, h = size * pose.Sy * scale;
        if (image != null)
        {
            double k = Math.Min(w / image.PixelWidth, h / image.PixelHeight);
            w = image.PixelWidth * k; h = image.PixelHeight * k;
            double cos = Math.Cos(-pose.Rot), sin = Math.Sin(-pose.Rot);
            Gdi.PointF Point(double dx, double dy) => new(x + dx * cos - dy * sin, y + dx * sin + dy * cos);
            var points = new[] { Point(-w / 2, -h / 2), Point(w / 2, -h / 2), Point(-w / 2, h / 2) };
            nint attributes = 0;
            try
            {
                if (alpha < 0.999)
                {
                    Gdi.Check(Gdi.GdipCreateImageAttributes(out attributes));
                    Gdi.Check(Gdi.GdipSetImageAttributesColorMatrix(attributes, 1, 1,
                        new float[] { 1,0,0,0,0, 0,1,0,0,0, 0,0,1,0,0, 0,0,0,(float)alpha,0, 0,0,0,0,1 }, 0, 0));
                }
                Gdi.Check(Gdi.GdipDrawImagePointsRect(Handle, image.Handle, points, 3, 0, 0, image.PixelWidth, image.PixelHeight, 2, attributes, 0, 0));
            }
            finally { if (attributes != 0) Gdi.GdipDisposeImageAttributes(attributes); }
        }
        else Gdi.GdipFillRectangle(Handle, gray, (float)(x - w / 2), (float)(y - h / 2), (float)w, (float)h);
        if (name.Length > 0 && alpha > 0.5)
        {
            var rect = new Gdi.RectF { X = (float)(x - labelWidth * scale / 2), Y = (float)(y + h / 2 + 3 * scale), W = (float)(labelWidth * scale), H = (float)(36 * scale) };
            rect.X++; rect.Y++;
            Gdi.GdipDrawString(Handle, name, name.Length, font, ref rect, format, shadow);
            rect.X--; rect.Y--;
            Gdi.GdipDrawString(Handle, name, name.Length, font, ref rect, format, white);
        }
    }
    public void Dispose()
    {
        Gdi.GdipDeleteStringFormat(format); Gdi.GdipDeleteFont(font);
        Gdi.GdipDeleteBrush(white); Gdi.GdipDeleteBrush(shadow); Gdi.GdipDeleteBrush(gray);
        Gdi.GdipDeleteGraphics(Handle);
    }
}

/// <summary>只读壁纸路径和铺法，生成遮罩，不修改系统壁纸。</summary>
public static class Wallpaper
{
    public static void Compose(LoadResult r)
    {
        uint c = Native.GetSysColor(Native.COLOR_DESKTOP);
        r.CurtainColor = NativeColor.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16));
        var path = new System.Text.StringBuilder(32768);
        Native.SystemParametersInfo(Native.SPI_GETDESKWALLPAPER, (uint)path.Capacity, path, 0);
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        string file = path.ToString();
        if (!File.Exists(file)) file = key?.GetValue("WallPaper") as string ?? "";
        if (!File.Exists(file))
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        if (!File.Exists(file)) { r.CurtainNote = "遮罩：纯色背景"; return; }
        using var img = NativeBitmap.Load(file);
        var sc = r.Screen;
        var bitmap = NativeBitmap.Create(sc.MonW, sc.MonH);
        try
        {
            using var dc = new NativeDrawing(bitmap);
            dc.Clear(r.CurtainColor);
            int.TryParse(key?.GetValue("WallpaperStyle") as string, out int style);
            double iw = img.PixelWidth, ih = img.PixelHeight, mw = sc.MonW, mh = sc.MonH;
            if (key?.GetValue("TileWallpaper") as string == "1")
            {
                double ox = (sc.VirtX - sc.MonX) % iw, oy = (sc.VirtY - sc.MonY) % ih;
                for (double y = oy > 0 ? oy - ih : oy; y < mh; y += ih)
                    for (double x = ox > 0 ? ox - iw : ox; x < mw; x += iw) dc.Image(img, x, y, iw, ih);
            }
            else if (style == 2) dc.Image(img, 0, 0, mw, mh);
            else if (style == 0) dc.Image(img, (mw - iw) / 2, (mh - ih) / 2, iw, ih);
            else
            {
                bool span = style == 22;
                double vw = span ? sc.VirtW : mw, vh = span ? sc.VirtH : mh;
                double k = style == 6 ? Math.Min(vw / iw, vh / ih) : Math.Max(vw / iw, vh / ih);
                dc.Image(img, (vw - iw * k) / 2 + (span ? sc.VirtX - sc.MonX : 0),
                    (vh - ih * k) / 2 + (span ? sc.VirtY - sc.MonY : 0), iw * k, ih * k);
            }
            r.Curtain = bitmap;
            r.CurtainNote = "遮罩：壁纸文件（原生 GDI+，WallpaperStyle=" + style + "）";
        }
        catch { bitmap.Dispose(); throw; }
    }
}
