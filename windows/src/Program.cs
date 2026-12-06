using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopDance;

public static class Program
{
    static DanceController? controller;
    [StructLayout(LayoutKind.Sequential)] struct CommonControls { public uint Size, Classes; }
    [DllImport("comctl32.dll")] static extern bool InitCommonControlsEx(ref CommonControls controls);
    [STAThread]
    public static int Main(string[] args)
    {
        using var com = new ComApartment();
        var controls = new CommonControls { Size = 8, Classes = 4 };
        if (!InitCommonControlsEx(ref controls)) return 2;
        string output = args.Length > 1 ? args[1] : "native-test-out";
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(output);
        if (args.Length > 0 && args[0] == "--livetest-after") return LiveTest.AfterKill(output);
        if (args.Length > 0 && args[0] == "--audiotest") return LiveTest.Audio(output);
        bool hold = args.Length > 0 && args[0] == "--livetest-hold";
        bool live = hold || (args.Length > 0 && args[0] == "--livetest");
        using var mutex = new Mutex(true, "Local\\DesktopDance-single-instance-7d0c1b0e", out bool first);
        if (!first)
        {
            if (!live) Native.MessageBox(0, L.T("DesktopDance 已经在运行了。", "DesktopDance is already running."), "DesktopDance", 0x40);
            return live ? 4 : 0;
        }
        Settings settings = Settings.Load();
        if (live) settings = new Settings { NoSave = true, FollowSystemAudio = false };
        L.Current = L.Parse(settings.Language) ?? L.SystemDefault();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--lang" && L.Parse(args[i + 1]) is Lang lang) L.Current = lang;
        Log.StartSession("DesktopDance Native AOT · " + RuntimeInformation.FrameworkDescription + " · " + Environment.OSVersion);
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new UiContext());
        controller = new DanceController(dispatcher) { BallName = settings.BallName, UseSystemAudio = settings.FollowSystemAudio };
        controller.HotKeys.Pressed = _ =>
        {
            var op = dispatcher.BeginInvoke(DispatcherPriority.Send, () => controller.EmergencyRestore());
            if (op.Wait(TimeSpan.FromSeconds(3)) != DispatcherOperationStatus.Completed && controller.StageUp)
                Process.GetCurrentProcess().Kill();
        };
        controller.HotKeys.Start();
        var panel = new PanelWindow(controller, settings);
        panel.Closed += () => Native.PostQuitMessage(0);
        panel.Show();
        controller.RefreshCatalog();
        LiveTest? test = live ? LiveTest.Attach(controller, panel, output, hold) : null;
        try
        {
            int status;
            while ((status = Native.GetMessage(out MSG msg, 0, 0, 0)) > 0)
            {
                if (panel.Handle == 0 || !Native.IsDialogMessageW(panel.Handle, ref msg))
                {
                    Native.TranslateMessage(ref msg);
                    Native.DispatchMessage(ref msg);
                }
            }
            return test?.ExitCode ?? (status < 0 ? 2 : 0);
        }
        finally
        {
            controller.EmergencyRestore();
            controller.HotKeys.Stop();
            panel.Close();
            dispatcher.InvokeShutdown();
            Log.Write("原生版本退出");
        }
    }
    internal static void OnError(Exception ex)
    {
        Log.Write("原生界面出错：" + ex);
        try { controller?.EmergencyRestore(new Msg("程序出错，已恢复桌面", "An error occurred; restored the desktop")); }
        catch { Process.GetCurrentProcess().Kill(); }
    }
}
