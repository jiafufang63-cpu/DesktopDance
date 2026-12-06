using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopDance;

public sealed class LiveTest
{
    readonly DanceController controller;
    readonly PanelWindow panel;
    readonly string output;
    readonly string reportPath;
    readonly StringBuilder report = new();
    bool failed;
    public int ExitCode { get; private set; } = 2;
    LiveTest(DanceController controller, PanelWindow panel, string output, bool hold)
    {
        this.controller = controller; this.panel = panel; this.output = output;
        reportPath = Path.Combine(output, hold ? "livetest-hold.txt" : "livetest.txt");
        Directory.CreateDirectory(output);
    }
    void Check(bool ok, string text)
    {
        report.AppendLine((ok ? "[PASS] " : "[FAIL] ") + text);
        failed |= !ok;
        File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(true));
    }
    static async Task Wait(Func<bool> condition, int seconds = 30)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Timed out after " + seconds + " seconds");
            await Task.Delay(50);
        }
    }
    void Click(int id) => Native.SendMessage(panel.Control(id), 0xf5, 0, 0); // BM_CLICK: real native control event
    [StructLayout(LayoutKind.Sequential)]
    struct ComboBoxInfo
    {
        public uint Size;
        public RECT Item, Button;
        public uint ButtonState;
        public nint Combo, Edit, List;
    }
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(nint combo, ref ComboBoxInfo info);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint GetListItemRect(nint list, uint message, nint item, ref RECT rect);
    void SelectWithMouse(int id, int value)
    {
        // Let the real Win32 list generate its own notification sequence, including
        // CBN_DROPDOWN / CBN_SELENDOK / CBN_CLOSEUP / CBN_SELCHANGE. Do not synthesize WM_COMMAND.
        nint combo = panel.Control(id);
        Native.SendMessage(combo, 0x14f, 1, 0); // CB_SHOWDROPDOWN
        var info = new ComboBoxInfo { Size = (uint)Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(combo, ref info) || !Native.IsWindowVisible(info.List))
            throw new InvalidOperationException("The native dropdown did not open");
        var rect = new RECT();
        if (GetListItemRect(info.List, 0x198, value, ref rect) == -1)
            throw new InvalidOperationException("The dropdown item has no rectangle");
        int x = (rect.Left + rect.Right) / 2, y = (rect.Top + rect.Bottom) / 2;
        nint point = (nint)((x & 0xffff) | (y & 0xffff) << 16);
        Native.SendMessage(info.List, 0x200, 0, point); // WM_MOUSEMOVE
        Native.SendMessage(info.List, 0x201, 1, point); // WM_LBUTTONDOWN
        Native.SendMessage(info.List, 0x202, 0, point); // WM_LBUTTONUP
    }
    void SelectWithKeyboard(int id, int value)
    {
        nint combo = panel.Control(id);
        void Key(int key)
        {
            Native.SendMessage(combo, 0x100, key, 1);
            Native.SendMessage(combo, 0x101, key, unchecked((nint)0xc0000001));
        }
        Native.SendMessage(combo, 0x14f, 1, 0);
        Key(0x24); // Home
        for (int i = 0; i < value; i++) Key(0x28); // Down
        Key(0x0d); // Enter
    }
    void CheckModeSelection(DanceMode mode, string input)
    {
        int index = Array.IndexOf(DanceModes.All, mode);
        Check(controller.Mode == mode && panel.Selection(PanelWindow.ModeId) == index &&
              panel.Text(PanelWindow.ModeId) == DanceModes.Title(mode),
            input + " dropdown selection updates the actual mode and display: " + mode);
    }
    void TestModeInput()
    {
        foreach (DanceMode mode in DanceModes.All)
        {
            SelectWithMouse(PanelWindow.ModeId, Array.IndexOf(DanceModes.All, mode));
            CheckModeSelection(mode, "Mouse");
        }
        foreach (DanceMode mode in DanceModes.All)
        {
            SelectWithKeyboard(PanelWindow.ModeId, Array.IndexOf(DanceModes.All, mode));
            CheckModeSelection(mode, "Keyboard");
        }
    }
    void Slide(int id, double value)
    {
        panel.SetSlider(id, value);
        Native.SendMessage(panel.Handle, 0x114, 8, panel.Control(id));
    }
    public static LiveTest Attach(DanceController controller, PanelWindow panel, string output, bool hold)
    {
        var test = new LiveTest(controller, panel, output, hold);
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            using var deadline = new Timer(_ => Environment.Exit(2), null, 240000, Timeout.Infinite);
            try
            {
                await test.Run(hold);
                if (hold) { deadline.Change(Timeout.Infinite, Timeout.Infinite); return; }
                test.ExitCode = test.failed ? 1 : 0;
            }
            catch (Exception ex) { test.Check(false, ex.ToString()); test.ExitCode = 1; }
            panel.Close();
        });
        return test;
    }
    async Task Run(bool hold)
    {
        Check(!RuntimeFeature.IsDynamicCodeSupported, "Native AOT runtime: dynamic code disabled");
        await Wait(() => controller.CatalogLoaded, 60);
        var before = DesktopLoader.ReadPositions();
        Check(before != null, "Read actual Explorer icon positions through native COM");
        Check(Native.IsWindowVisible(panel.Handle), "Native control panel is visible");
        SavePanel(panel, Path.Combine(output, "panel-" + L.Code(L.Current) + ".png"));
        TestModeInput();
        if (failed) throw new InvalidOperationException("Native dropdown input regression failed");
        Click(PanelWindow.StartId);
        await Wait(() => controller.State == DanceState.Running && controller.CurrentPoses.Length > 0, 60);
        await Task.Delay(1500);
        Check(controller.StageUp && Native.FindWindow(null, "DesktopDance Stage") != 0, "Start button opens the native stage");
        Check(controller.DancerCount > 0 && controller.CurrentPoses.Length >= controller.DancerCount, "Stage has real dancer poses");
        Check(controller.HotKeys.EscapeRegistered, "Global Escape hotkey registered");
        Check(controller.Fps > 0, "Animation frames advance: " + controller.Fps + " FPS");
        report.AppendLine("Layer: " + controller.StageLayerNote);
        if (hold)
        {
            if (before == null || failed) throw new InvalidOperationException("Hold test could not establish the desktop baseline");
            SaveSnapshot(Path.Combine(output, "before-kill.json"), before);
            File.WriteAllText(Path.Combine(output, "hold-ready.txt"), Environment.ProcessId.ToString());
            return;
        }
        foreach (DanceMode mode in DanceModes.All)
        {
            SelectWithMouse(PanelWindow.ModeId, Array.IndexOf(DanceModes.All, mode));
            await Task.Delay(800);
            Check(controller.Mode == mode && panel.Selection(PanelWindow.ModeId) == Array.IndexOf(DanceModes.All, mode),
                "Mode control -> choreography: " + mode);
            Check(panel.Text(PanelWindow.ModeId) == DanceModes.Title(mode), "Mode dropdown displays the actual selected mode");
            nint window = Native.FindWindow(null, "DesktopDance Stage");
            SaveWindow(window, Path.Combine(output, "stage-" + mode.ToString().ToLowerInvariant() + ".png"));
        }
        Click(PanelWindow.AutoId);
        Check(controller.AutoSwitch && panel.Checked(PanelWindow.AutoId), "Auto-switch checkbox updates controller");
        // Advance the shared beat clock faster so an actual automatic mode switch is exercised.
        DanceMode automaticFrom = controller.Mode;
        controller.Speed = 60;
        await Wait(() => controller.Mode != automaticFrom, 15);
        Check(controller.Mode != automaticFrom && panel.Selection(PanelWindow.ModeId) == Array.IndexOf(DanceModes.All, controller.Mode),
            "Auto switch changes the actual mode and updates its control");
        Click(PanelWindow.AutoId);
        Slide(PanelWindow.SpeedId, 1.5);
        Slide(PanelWindow.AmpId, 1.8);
        Check(Math.Abs(controller.Speed - 1.5) < 0.01 && Math.Abs(controller.Amp - 1.8) < 0.01, "Speed and size sliders update shared engine");
        Click(PanelWindow.PauseId);
        await Task.Delay(100);
        double beat = controller.BeatNow;
        await Task.Delay(500);
        Check(controller.State == DanceState.Paused && controller.BeatNow == beat, "Pause freezes the actual beat clock");
        Check(panel.Text(PanelWindow.StartId) == L.T("继续", "Resume"), "Pause updates Start to Resume");
        Slide(PanelWindow.CountId, 12);
        Click(PanelWindow.StartId);
        await Wait(() => controller.State == DanceState.Running && controller.DancerCount == 12);
        Check(panel.Text(PanelWindow.CountLabelId) == "12", "Count change while paused takes effect on resume");
        Slide(PanelWindow.CountId, 48);
        await Wait(() => controller.DancerCount == 48, 60);
        Check(controller.DancerCount == 48 && controller.CurrentPoses.Length >= 48, "Live count change rebuilds actual stage");
        var names = controller.CandidateNames();
        if (names.Count > 1)
        {
            SelectWithMouse(PanelWindow.BallId, 2);
            await Wait(() => DesktopLoader.Matches(controller.BallInUse, names[1]), 60);
            Check(DesktopLoader.Matches(controller.BallInUse, names[1]), "Ball menu changes the actual ball icon");
            Check(panel.Text(PanelWindow.BallId) == controller.BallName, "Ball dropdown displays the actual selected icon");
        }
        bool show = controller.ShowLabels;
        Click(PanelWindow.NamesId);
        Check(controller.ShowLabels != show, "Names checkbox controls stage labels");
        Click(PanelWindow.MusicId);
        Check(controller.UseSystemAudio, "System audio checkbox enables capture");
        await Task.Delay(1000);
        Click(PanelWindow.MusicId);
        Check(!controller.UseSystemAudio, "System audio can be stopped");
        Click(PanelWindow.HideId);
        Check(panel.Checked(PanelWindow.HideId), "Capture exclusion can be enabled");
        Click(PanelWindow.HideId);
        SelectWithMouse(PanelWindow.LanguageId, 1);
        Check(L.Current == Lang.En && panel.Text(PanelWindow.PauseId) == "Pause", "English updates native controls during dance");
        Check(panel.Text(PanelWindow.LanguageId) == "English", "English language selection stays in sync");
        SavePanel(panel, Path.Combine(output, "panel-en.png"));
        SelectWithMouse(PanelWindow.LanguageId, 0);
        Check(L.Current == Lang.Zh && panel.Text(PanelWindow.PauseId) == "暂停", "Chinese updates native controls during dance");
        Check(panel.Text(PanelWindow.LanguageId) == "中文", "Chinese language selection stays in sync");
        SavePanel(panel, Path.Combine(output, "panel-zh.png"));
        Click(PanelWindow.RestoreId);
        await Wait(() => controller.State == DanceState.Idle);
        VerifyRestored(before, "Restore button");
        Click(PanelWindow.StartId);
        await Wait(() => controller.State == DanceState.Running);
        await Wait(() => controller.HotKeys.EscapeRegistered);
        keybd_event(0x1b, 0, 0, 0); keybd_event(0x1b, 0, 2, 0);
        await Wait(() => controller.State == DanceState.Idle, 5);
        VerifyRestored(before, "Global Escape");
        Click(PanelWindow.StartId);
        await Wait(() => controller.State == DanceState.Running);
        nint stage = Native.FindWindow(null, "DesktopDance Stage");
        Native.SendMessage(stage, 0x201, 1, 0);
        await Wait(() => controller.State == DanceState.Idle);
        VerifyRestored(before, "Stage mouse click");
        Click(PanelWindow.StartId);
        await Wait(() => controller.State == DanceState.Running);
        Native.SendMessage(panel.Handle, 0x7e, 32, 0); // WM_DISPLAYCHANGE
        await Wait(() => controller.State == DanceState.Idle);
        VerifyRestored(before, "Display settings change");
        Check(controller.State == DanceState.Idle && !controller.StageUp, "Clean final state");
    }
    void VerifyRestored(Dictionary<string, POINT>? before, string method)
    {
        Check(!controller.StageUp && Native.FindWindow(null, "DesktopDance Stage") == 0, method + ": stage window destroyed");
        var now = DesktopLoader.ReadPositions();
        Check(Same(before, now), method + ": every desktop icon retains its original position");
    }
    static bool Same(Dictionary<string, POINT>? before, Dictionary<string, POINT>? after)
    {
        if (before == null || after == null || before.Count != after.Count) return false;
        foreach (var kv in before)
            if (!after.TryGetValue(kv.Key, out var p) || p.X != kv.Value.X || p.Y != kv.Value.Y) return false;
        return true;
    }
    static void SaveSnapshot(string path, Dictionary<string, POINT> positions)
    {
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        foreach (var kv in positions)
        {
            writer.WritePropertyName(kv.Key); writer.WriteStartArray();
            writer.WriteNumberValue(kv.Value.X); writer.WriteNumberValue(kv.Value.Y); writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
    public static int AfterKill(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "before-kill.json")));
            var before = new Dictionary<string, POINT>();
            foreach (var property in doc.RootElement.EnumerateObject())
                before[property.Name] = new POINT { X = property.Value[0].GetInt32(), Y = property.Value[1].GetInt32() };
            bool stageGone = Native.FindWindow(null, "DesktopDance Stage") == 0;
            bool same = Same(before, DesktopLoader.ReadPositions());
            File.WriteAllText(Path.Combine(output, "livetest-kill.txt"),
                (stageGone ? "[PASS]" : "[FAIL]") + " Killed process leaves no stage window\n" +
                (same ? "[PASS]" : "[FAIL]") + " All " + before.Count + " desktop icon positions unchanged\n");
            return stageGone && same ? 0 : 1;
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(output, "livetest-kill.txt"), "[FAIL] " + ex); return 1; }
    }
    public static void Render(string output, LoadResult? load, MotionClip? clip)
    {
        var items = load?.Items ?? new List<DancerItem>();
        if (items.Count == 0) throw new InvalidOperationException("No icons to render");
        using var host = new StageHost(1280, 720, 48, 76, 1, items);
        host.SetCurtain(load?.Curtain, load?.CurtainColor ?? NativeColor.FromRgb(20, 20, 20));
        host.SetLabelsVisible(true, 0);
        foreach (DanceMode mode in DanceModes.All)
        {
            var ch = new Choreographer { Clip = clip, Stage = new RectD(56, 40, 1168, 640) };
            var homes = new Pose[items.Count];
            for (int i = 0; i < homes.Length; i++) homes[i] = new Pose(new Vec(100 + i * 20, 400));
            ch.SetMode(mode, 0, homes);
            Pose[] poses = homes;
            for (int i = 0; i < 480; i++)
                poses = ch.Poses(items.Count, new Tempo { Beat = i / 30.0, DBeat = 1 / 30.0, Dt = 1 / 60.0, Energy = 0.55, Pulse = 0.5 });
            host.Apply(poses);
            host.RenderToBitmap().Save(Path.Combine(output, "native-" + mode.ToString().ToLowerInvariant() + ".png"));
        }
    }
    public static int Audio(string output)
    {
        Directory.CreateDirectory(output);
        string wave = Path.Combine(Path.GetFullPath(output), "synthetic-128bpm.wav");
        const int rate = 48000, samples = rate * 16;
        using (var writer = new BinaryWriter(File.Create(wave)))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1);
            writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate % (60.0 / 128);
                writer.Write((short)(0.28 * short.MaxValue * Math.Exp(-t / 0.09) * Math.Sin(2 * Math.PI * 100 * t)));
            }
        }
        var analyzer = new BeatAnalyzer();
        var capture = new SystemAudioCapture(analyzer);
        using var tone = new NativeTestTone();
        var clock = new BeatClock();
        var text = new StringBuilder();
        bool heard = false, connected = false, played = false;
        try
        {
            var error = capture.Start();
            connected = error == null && capture.Running;
            if (connected)
            {
                // Render to exactly the same Multimedia endpoint as loopback, regardless
                // of per-application/default-console audio routing on this computer.
                played = tone.Start();
                double last = Clock.Now, end = last + 17;
                while (Clock.Now < end)
                {
                    Thread.Sleep(20);
                    double now = Clock.Now;
                    clock.Update(now-last, now, analyzer.Drain(now), 1); last = now;
                    heard |= capture.Hearing;
                }
            }
            text.AppendLine((connected ? "[PASS]" : "[FAIL]") + " WASAPI loopback starts: " + error?.Text);
            text.AppendLine("[INFO] Endpoint muted: " + tone.EndpointMuted + "; volume: " + tone.EndpointVolume.ToString("0.00"));
            text.AppendLine((played ? "[PASS]" : "[FAIL]") + " Synthetic 128 BPM audio playback");
            text.AppendLine((heard ? "[PASS]" : "[FAIL]") + " Real audio samples received: " + analyzer.DebugSummary());
            bool tempo = Math.Abs(clock.Bpm - 128) < 6;
            text.AppendLine((tempo ? "[PASS]" : "[FAIL]") + " Detected tempo: " + clock.Bpm.ToString("0.0") + " BPM");
            File.WriteAllText(Path.Combine(output, "audiotest.txt"), text.ToString());
            return connected && played && heard && tempo ? 0 : 1;
        }
        finally { tone.Dispose(); capture.Stop(); }
    }
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    static void SavePanel(PanelWindow panel, string path)
        => SaveWindow(panel.Handle, path);
    static void SaveWindow(nint window, string path)
    {
        Native.GetWindowRect(window, out RECT rect);
        using var bitmap = NativeBitmap.Create(rect.Right - rect.Left, rect.Bottom - rect.Top);
        bitmap.CaptureWindow(window);
        bitmap.Save(path);
    }
}
