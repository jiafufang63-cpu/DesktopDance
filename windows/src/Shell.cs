using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DesktopDance;

// No RCWs, reflection activation, dynamic dispatch, or writes to Explorer.
internal readonly struct ComApartment : IDisposable
{
    readonly bool initialized;
    public ComApartment()
    {
        int hr = Native.CoInitializeEx(0, 2);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        initialized = true;
    }
    public void Dispose() { if (initialized) Native.CoUninitialize(); }
}

internal unsafe class ShellObject : IDisposable
{
    protected nint ptr;
    public ShellObject(nint value) { ptr = value; }
    protected nint Slot(int index) => (*(nint**)ptr)[index];
    public nint Query(Guid iid)
    {
        nint value = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(0))(ptr, &iid, &value);
        return hr >= 0 ? value : 0;
    }
    public void Dispose()
    {
        if (ptr == 0) return;
        ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(2))(ptr);
        ptr = 0;
        GC.SuppressFinalize(this);
    }
    // These wrappers are always disposed on their creating COM apartment.
}

[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
internal unsafe sealed class IShellItem : ShellObject
{
    public IShellItem(nint value) : base(value) { }
    public int GetDisplayName(uint kind, out nint value)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(5))(ptr, kind, &result);
        value = result;
        return hr;
    }
    public int BindToHandler(nint context, ref Guid handler, ref Guid iid, out object? value)
    {
        nint result = 0;
        fixed (Guid* h = &handler, i = &iid)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, Guid*, nint*, int>)Slot(3))(ptr, context, h, i, &result);
            value = result == 0 ? null : new IEnumShellItems(result);
            return hr;
        }
    }
    public IShellItemImageFactory? GetImageFactory()
    {
        nint factory = Query(new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"));
        return factory == 0 ? null : new IShellItemImageFactory(factory);
    }
}

internal unsafe sealed class IShellItemImageFactory : ShellObject
{
    public IShellItemImageFactory(nint value) : base(value) { }
    public int GetImage(SIZE size, int flags, out nint bitmap)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, SIZE, int, nint*, int>)Slot(3))(ptr, size, flags, &result);
        bitmap = result;
        return hr;
    }
}

[Guid("70629033-e363-4a28-a567-0db78006e6d7")]
internal unsafe sealed class IEnumShellItems : ShellObject
{
    public IEnumShellItems(nint value) : base(value) { }
    public int Next(uint count, out IShellItem? item, out uint fetched)
    {
        nint result = 0;
        uint n = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Slot(3))(ptr, count, &result, &n);
        item = result == 0 ? null : new IShellItem(result);
        fetched = n;
        return hr;
    }
}

internal static partial class Native
{
    [DllImport("ole32.dll")] internal static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32.dll")] internal static extern void CoUninitialize();
    [DllImport("ole32.dll")] internal static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint value);
    [DllImport("shell32.dll", EntryPoint = "SHCreateItemFromParsingName", CharSet = CharSet.Unicode)]
    static extern int CreateShellItem(string path, nint context, ref Guid iid, out nint value);
    [DllImport("shell32.dll", EntryPoint = "SHCreateItemFromIDList")]
    static extern int CreateShellItem(nint pidl, ref Guid iid, out nint value);
    public static int SHCreateItemFromParsingName(string path, nint context, ref Guid iid, out IShellItem? item)
    {
        int hr = CreateShellItem(path, context, ref iid, out nint p);
        item = p == 0 ? null : new IShellItem(p);
        return hr;
    }
    public static int SHCreateItemFromIDList(nint pidl, ref Guid iid, out IShellItem? item)
    {
        int hr = CreateShellItem(pidl, ref iid, out nint p);
        item = p == 0 ? null : new IShellItem(p);
        return hr;
    }
}

public static partial class DesktopLoader
{
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Value;
    }

    static unsafe DesktopView? ReadDesktopView(List<string> diag)
    {
        DesktopView? result = null;
        nint sw = 0, desktop = 0, service = 0, browser = 0, view = 0, folder = 0;
        static nint Slot(nint p, int n) => (*(nint**)p)[n];
        static nint Query(nint p, Guid iid)
        {
            nint value = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(p, 0))(p, &iid, &value);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            return value;
        }
        static void Free(nint p) { if (p != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(p, 2))(p); }
        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        try
        {
            Check(Native.CoCreateInstance(ShellGuids.CLSID_ShellWindows, 0, 4,
                new Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), out sw));
            var loc = new Variant { Type = 3, Value = 0 }; // VT_I4 / CSIDL_DESKTOP
            var root = new Variant();
            int hwnd = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, Variant*, Variant*, int, int*, int, nint*, int>)Slot(sw, 15))
                (sw, &loc, &root, ShellGuids.SWC_DESKTOP, &hwnd, ShellGuids.SWFO_NEEDDISPATCH, &desktop));
            if (desktop == 0) return null;
            service = Query(desktop, new Guid("6D5140C1-7436-11CE-8034-00AA006009FA"));
            Guid sid = ShellGuids.SID_STopLevelBrowser, iid = new Guid("000214E2-0000-0000-C000-000000000046");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(service, 3))(service, &sid, &iid, &browser));
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(browser, 15))(browser, &view));
            folder = Query(view, new Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"));
            var dv = new DesktopView();
            result = dv;
            nint defView = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(view, 3))(view, &defView));
            nint list = Native.FindWindowEx(defView, 0, "SysListView32", null);
            if (list != 0)
            {
                dv.HasList = Native.GetWindowRect(list, out dv.ListRect);
                dv.IconsVisible = Native.IsWindowVisible(list);
            }
            int count = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int*, int>)Slot(folder, 7))(folder, ShellGuids.SVGIO_ALLVIEW, &count));
            POINT spacing;
            Check(((delegate* unmanaged[Stdcall]<nint, POINT*, int>)Slot(folder, 12))(folder, &spacing));
            dv.Spacing = spacing;
            for (int i = 0; i < count && i < 2000; i++)
            {
                nint pidl = 0;
                int hr = ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(folder, 6))(folder, i, &pidl);
                if (hr < 0 || pidl == 0) continue;
                POINT pos;
                hr = ((delegate* unmanaged[Stdcall]<nint, nint, POINT*, int>)Slot(folder, 11))(folder, pidl, &pos);
                if (hr < 0) { Marshal.FreeCoTaskMem(pidl); continue; }
                var vi = new ViewItem
                {
                    Pidl = pidl, Pos = pos,
                    Name = NameFromPidl(pidl, ShellGuids.SIGDN_NORMALDISPLAY),
                    Key = NameFromPidl(pidl, ShellGuids.SIGDN_DESKTOPABSOLUTEPARSING),
                };
                if (vi.Key.Length == 0) vi.Key = "名字:" + vi.Name;
                dv.Items.Add(vi);
            }
            return dv;
        }
        catch (Exception ex)
        {
            result?.FreePidls();
            diag.Add("原生桌面 COM：" + ex.Message);
            return null;
        }
        finally { Free(folder); Free(view); Free(browser); Free(service); Free(desktop); Free(sw); }
    }
}
