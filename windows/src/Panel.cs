using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopDance;

public sealed class PanelWindow : NativeWindow
{
    public const int StartId = 101, PauseId = 102, RestoreId = 103, ModeId = 104, AutoId = 105,
        BallId = 106, MusicId = 107, SpeedId = 108, AmpId = 109, CountId = 110,
        NamesId = 111, HideId = 112, LanguageId = 113, CountLabelId = 114, StatusId = 115;
    readonly DanceController controller;
    readonly Settings settings;
    readonly Dictionary<int, nint> controls = new();
    readonly Dictionary<int, string[]> choices = new();
    readonly nint font, smallFont, hintFont;
    readonly double scale;
    bool updating, captureUnsupported, closed;
    const uint WindowStyle = 0x00ca0000, ExtendedStyle = 0x00010008;
    int clientWidth, statusY, statusHeight;
    public event Action? Closed;
    public PanelWindow(DanceController controller, Settings settings)
    {
        this.controller = controller; this.settings = settings;
        var sc = ScreenInfo.Read();
        scale = sc.Scale;
        int Px(double value) => (int)Math.Round(value * scale);
        int w = Px(340), h = Px(380);
        Create("DesktopDance", WindowStyle, ExtendedStyle,
            sc.WorkX + Px(16), Math.Max(sc.WorkY, sc.WorkY + sc.WorkH - h - Px(16)), w, h);
        font = Native.CreateFontW(-Px(12), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        smallFont = Native.CreateFontW(-Px(11), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        hintFont = Native.CreateFontW(-Px(11), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        Add(StartId, "BUTTON", "", 0x10001, 16, 14, 76, 26);
        Add(PauseId, "BUTTON", "", 0x10000, 100, 14, 76, 26);
        Add(RestoreId, "BUTTON", "", 0x10000, 184, 14, 76, 26);
        Caption(201, 48); Add(ModeId, "COMBOBOX", "", 0x210003, 54, 48, 110, 220);
        Add(AutoId, "BUTTON", "", 0x10003, 174, 48, 134, 22);
        Caption(202, 80); Add(BallId, "COMBOBOX", "", 0x210003, 54, 80, 250, 260);
        Add(MusicId, "BUTTON", "", 0x12003, 16, 110, 292, 22);
        Caption(203, 134); AddSlider(SpeedId, 0.5, 2, 1, 134, 254);
        Caption(204, 160); AddSlider(AmpId, 0.3, 2, 1, 160, 254);
        Caption(205, 186); AddSlider(CountId, 12, 96, 48, 186, 154);
        Add(CountLabelId, "STATIC", "48", 0, 214, 188, 22, 22);
        Add(NamesId, "BUTTON", "", 0x10003, 244, 186, 64, 22);
        Add(HideId, "BUTTON", "", 0x12003, 16, 212, 292, 22);
        Caption(206, 242); Add(LanguageId, "COMBOBOX", "", 0x210003, 54, 242, 110, 120);
        Add(207, "STATIC", "", 0, 16, 274, 292, 18);
        Add(StatusId, "STATIC", "", 0, 16, 298, 292, 50);
        Native.SendMessage(controls[HideId], 0x30, smallFont, 1);
        Native.SendMessage(controls[StatusId], 0x30, smallFont, 1);
        Native.SendMessage(controls[207], 0x30, hintFont, 1);
        controller.Changed += Refresh;
        controller.CatalogChanged += ReloadBallMenu;
        DisplayChanged += () =>
        {
            if (controller.State != DanceState.Idle)
                controller.EmergencyRestore(new Msg("屏幕设置变了，已恢复桌面", "Display settings changed; restored the desktop"));
        };
        ApplyLanguage();
        ReloadBallMenu();
        SetChecked(HideId, settings.HidePanelFromCapture);
        Refresh();
        ApplyCaptureVisibility();
    }
    void Add(int id, string cls, string text, uint style, int x, int y, int w, int h)
    {
        int Px(int n) => (int)Math.Round(n * scale);
        if (cls == "STATIC") style |= 0x80; // SS_NOPREFIX: display '&' literally
        nint handle = Native.CreateWindowEx(0, cls, text, 0x50000000 | style, Px(x), Px(y), Px(w), Px(h), Handle, id, Native.GetModuleHandle(null), 0);
        if (handle == 0) throw new System.ComponentModel.Win32Exception();
        controls.Add(id, handle);
        Native.SendMessage(handle, 0x30, font, 1);
    }
    int Px(double value) => (int)Math.Round(value * scale);
    void Caption(int id, int y) => Add(id, "STATIC", "", 0, 16, y + 3, 38, 22);
    void AddSlider(int id, double min, double max, double value, int y, int width)
    {
        Add(id, "msctls_trackbar32", "", 0x10050, 54, y, width, 22); // no ticks; fixed rectangular thumb
        Native.SendMessage(controls[id], 0x41b, Px(18), 0);
        int lo = (int)(min * 100), hi = (int)(max * 100);
        Native.SendMessage(controls[id], 0x406, 1, (nint)(lo | hi << 16)); // TBM_SETRANGE
        SetSlider(id, value);
    }
    public nint Control(int id) => controls[id];
    public string Text(int id)
    {
        var sb = new StringBuilder(4096);
        Native.GetWindowText(controls[id], sb, sb.Capacity);
        return sb.ToString();
    }
    public bool Checked(int id) => Native.SendMessage(controls[id], 0xf0, 0, 0) == 1;
    public void SetChecked(int id, bool value) => Native.SendMessage(controls[id], 0xf1, value ? 1 : 0, 0);
    public int Selection(int id) => (int)Native.SendMessage(controls[id], 0x147, 0, 0);
    public void SetSelection(int id, int index) => Native.SendMessage(controls[id], 0x14e, index, 0);
    public double SliderValue(int id) => (int)Native.SendMessage(controls[id], 0x400, 0, 0) / 100.0;
    public void SetSlider(int id, double value) => Native.SendMessage(controls[id], 0x405, 1, (nint)(int)Math.Round(value * 100));
    void Text(int id, string text) => Native.SetWindowText(controls[id], text);
    void Items(int id, string[] values, int selected)
    {
        choices[id] = values;
        Native.SendMessage(controls[id], 0x14b, 0, 0);
        foreach (string value in values) Native.SendText(controls[id], 0x143, 0, value);
        SetSelection(id, selected);
    }
    public void Show()
    {
        var screen = ScreenInfo.Read();
        Native.GetWindowRect(Handle, out RECT bounds);
        Native.SetWindowPos(Handle, 0, screen.WorkX + Px(16),
            Math.Max(screen.WorkY, screen.WorkY + screen.WorkH - (bounds.Bottom - bounds.Top) - Px(16)),
            0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        Native.ShowWindow(Handle, 5);
        // SetWindowPos also makes the panel visible when STARTUPINFO requests SW_HIDE.
        Native.SetWindowPos(Handle, (nint)(-1), 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x40);
        Native.UpdateWindow(Handle);
    }
    void ApplyLanguage()
    {
        updating = true;
        try
        {
            Text(PauseId, L.T("暂停", "Pause")); Text(RestoreId, L.T("恢复桌面", "Restore"));
            Text(AutoId, L.T("自动切换", "Auto switch")); Text(NamesId, L.T("图标名称", "Names"));
            Text(MusicId, L.T("跟着电脑正在播放的音乐跳", "Follow the music playing on this PC"));
            Text(HideId, L.T("截屏 / 录屏时隐藏本窗口", "Hide this window from screenshots / recordings"));
            Text(201, L.T("模式", "Mode")); Text(202, L.T("篮球", "Ball"));
            Text(203, L.T("速度", "Speed")); Text(204, L.T("幅度", "Size"));
            Text(205, L.T("数量", "Number")); Text(206, L.T("语言", "Language"));
            Text(207, L.T("Esc：立刻恢复桌面", "Press Esc to restore instantly"));
            var modes = new string[DanceModes.All.Length];
            for (int i = 0; i < modes.Length; i++) modes[i] = DanceModes.Title(DanceModes.All[i]);
            Items(ModeId, modes, Array.IndexOf(DanceModes.All, controller.Mode));
            Items(LanguageId, new[] { "中文", "English" }, L.Current == Lang.Zh ? 0 : 1);
            LayoutControls();
        }
        finally { updating = false; }
    }
    public void ReloadBallMenu()
    {
        updating = true;
        try
        {
            var names = controller.CandidateNames();
            names.Insert(0, L.T("自动（第一个图标）", "Auto (first icon)"));
            int index = controller.BallName.Length == 0 ? 0 : names.FindIndex(1, n => DesktopLoader.Matches(n, controller.BallName));
            if (index < 0) { names.Add(controller.BallName); index = names.Count - 1; }
            Items(BallId, names.ToArray(), index);
        }
        finally { updating = false; }
    }
    public void Refresh()
    {
        updating = true;
        try
        {
            var state = controller.State;
            Text(StartId, state == DanceState.Paused ? L.T("继续", "Resume") : L.T("开始蹦迪", "Start"));
            Native.EnableWindow(controls[StartId], state == DanceState.Idle || state == DanceState.Paused);
            Native.EnableWindow(controls[PauseId], state == DanceState.Running);
            Native.EnableWindow(controls[RestoreId], state != DanceState.Idle);
            SetSelection(ModeId, Array.IndexOf(DanceModes.All, controller.Mode));
            SetChecked(AutoId, controller.AutoSwitch); SetChecked(NamesId, controller.ShowLabels);
            SetChecked(MusicId, controller.UseSystemAudio);
            Text(CountLabelId, controller.TargetCount.ToString());
            Text(StatusId, controller.StatusText + (captureUnsupported ? L.T("\n系统不支持录屏隐藏", "\nCapture exclusion is unavailable") : ""));
            ResizeToContent();
        }
        finally { updating = false; }
    }
    int MeasureText(int id, int width, nint textFont, int minimum)
    {
        nint dc = Native.GetDC(Handle), previous = Native.SelectObject(dc, textFont);
        try
        {
            var rect = new RECT { Right = Px(width) };
            Native.DrawText(dc, Text(id), -1, ref rect, 0xc10); // word wrap, calculate, literal '&'
            return Math.Max(minimum, (int)Math.Ceiling((rect.Bottom - rect.Top) / scale));
        }
        finally { Native.SelectObject(dc, previous); Native.ReleaseDC(Handle, dc); }
    }
    void Move(int id, int x, int y, int width, int height)
    {
        Native.SetWindowPos(controls[id], 0, Px(x), Px(y), Px(width), Px(height),
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }
    void LayoutControls()
    {
        bool english = L.Current == Lang.En;
        clientWidth = english ? 344 : 324;
        int cap = english ? 62 : 38, x = 16 + cap, right = clientWidth - 16;
        Move(201, 16, 51, cap, 22);
        Move(202, 16, 83, cap, 22);
        Move(ModeId, x, 48, 110, 220);
        Move(AutoId, x + 120, 48, right - x - 120, 22);
        Move(BallId, x, 80, right - x, 260);
        int musicHeight = MeasureText(MusicId, right - 36, font, 22);
        Move(MusicId, 16, 110, right - 16, musicHeight);
        int speedY = 110 + musicHeight + 2, ampY = speedY + 26, countY = ampY + 26;
        Move(203, 16, speedY + 3, cap, 22);
        Move(204, 16, ampY + 3, cap, 22);
        Move(205, 16, countY + 3, cap, 22);
        Move(SpeedId, x, speedY, right - x, 22);
        Move(AmpId, x, ampY, right - x, 22);
        int namesWidth = english ? 58 : 64, numberX = right - namesWidth - 30;
        Move(CountId, x, countY, numberX - x - 6, 22);
        Move(CountLabelId, numberX, countY + 2, 22, 22);
        Move(NamesId, right - namesWidth, countY, namesWidth, 22);
        int hideY = countY + 26, hideHeight = MeasureText(HideId, right - 36, smallFont, 22);
        Move(HideId, 16, hideY, right - 16, hideHeight);
        int languageY = hideY + hideHeight + 8;
        Move(206, 16, languageY + 3, cap, 22);
        Move(LanguageId, x, languageY, 110, 120);
        int hintY = languageY + 32;
        Move(207, 16, hintY, right - 16, 18);
        statusY = hintY + 24;
        statusHeight = -1;
        ResizeToContent();
        Native.InvalidateRect(Handle, 0, true);
    }
    void ResizeToContent()
    {
        if (clientWidth == 0) return;
        int height = MeasureText(StatusId, clientWidth - 32, smallFont, 14);
        if (height == statusHeight) return;
        statusHeight = height;
        Move(StatusId, 16, statusY, clientWidth - 32, height);
        var bounds = new RECT { Right = Px(clientWidth), Bottom = Px(statusY + height + 14) };
        if (!Native.AdjustWindowRectExForDpi(ref bounds, WindowStyle, false, ExtendedStyle, (uint)Px(96)))
            throw new System.ComponentModel.Win32Exception();
        Native.GetWindowRect(Handle, out RECT previous);
        var screen = ScreenInfo.Read();
        int width = bounds.Right - bounds.Left, outerHeight = bounds.Bottom - bounds.Top;
        int x = Math.Max(screen.WorkX, Math.Min(previous.Left, screen.WorkX + screen.WorkW - width));
        int y = Math.Max(screen.WorkY, Math.Min(previous.Top, screen.WorkY + screen.WorkH - outerHeight - Px(16)));
        Native.SetWindowPos(Handle, 0, x, y, width, outerHeight, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        Native.InvalidateRect(Handle, 0, true);
    }
    void ApplyCaptureVisibility()
    {
        bool ok = Native.SetWindowDisplayAffinity(Handle, settings.HidePanelFromCapture ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE);
        captureUnsupported = settings.HidePanelFromCapture && !ok;
    }
    void ProcessSelection(int id)
    {
        int index = Selection(id);
        if (id == ModeId && index >= 0 && index < DanceModes.All.Length)
            controller.Mode = DanceModes.All[index];
        else if (id == BallId && index >= 0 && index < choices[id].Length)
        {
            controller.BallName = settings.BallName = index == 0 ? "" : choices[id][index];
            settings.Save();
        }
        else if (id == LanguageId && (index == 0 || index == 1))
        {
            L.Current = index == 1 ? Lang.En : Lang.Zh;
            settings.Language = L.Code(L.Current); settings.Save();
            ApplyLanguage(); ReloadBallMenu();
        }
        Refresh();
    }
    void Command(int id, int notification)
    {
        if (updating) return;
        if (notification == 0)
        {
            switch (id)
            {
                case StartId: controller.Start(); break;
                case PauseId: controller.TogglePause(); break;
                case RestoreId: controller.Stop(true); break;
                case AutoId: controller.AutoSwitch = Checked(id); break;
                case MusicId: controller.UseSystemAudio = settings.FollowSystemAudio = Checked(id); settings.Save(); break;
                case NamesId: controller.ShowLabels = Checked(id); break;
                case HideId: settings.HidePanelFromCapture = Checked(id); settings.Save(); ApplyCaptureVisibility(); break;
                default: return;
            }
            Refresh();
            return;
        }
        // A real mouse selection sends CBN_SELENDOK (9) and CBN_SELCHANGE (1).
        // Process both; never refresh on CBN_CLOSEUP (8), because that would
        // overwrite the pending selection before the combo sends CBN_SELCHANGE.
        if ((notification == 1 || notification == 9) &&
            (id == ModeId || id == BallId || id == LanguageId))
            ProcessSelection(id);
    }
    protected override nint WndProc(uint msg, nint wp, nint lp)
    {
        if (msg == 0x138 || msg == 0x135 || msg == 0x133 || msg == 0x134)
        {
            uint color = 0;
            if (controls.TryGetValue(StatusId, out nint status) && lp == status) color = 0x696969;
            else
                for (int id = 201; id <= 206; id++)
                    if (controls.TryGetValue(id, out nint caption) && lp == caption) { color = 0x808080; break; }
            Native.SetTextColor(wp, color);
            Native.SetBkColor(wp, 0xffffff);
            Native.SetBkMode(wp, 1);
            return Native.GetStockObject(0); // shared WHITE_BRUSH; no per-control gray backgrounds
        }
        if (msg == 0x4e && lp != 0)
        {
            var header = Marshal.PtrToStructure<Native.NotifyHeader>(lp);
            if (header.Code == -12 && (header.Id == SpeedId || header.Id == AmpId || header.Id == CountId))
                return DrawSlider(Marshal.PtrToStructure<Native.CustomDraw>(lp));
        }
        if (msg == 0x111) { Command((int)(wp & 0xffff), (int)((wp >> 16) & 0xffff)); return 0; }
        if (msg == 0x114 && !updating)
        {
            if (lp == controls[SpeedId]) controller.Speed = SliderValue(SpeedId);
            if (lp == controls[AmpId]) controller.Amp = SliderValue(AmpId);
            if (lp == controls[CountId])
            {
                controller.TargetCount = (int)Math.Round(SliderValue(CountId));
                ReloadBallMenu(); Refresh();
            }
            return 0;
        }
        return base.WndProc(msg, wp, lp);
    }
    nint DrawSlider(Native.CustomDraw draw)
    {
        if (draw.Stage == 1) return 0x20; // request item paint notifications
        if (draw.Stage != 0x10001 || (draw.Item != 2 && draw.Item != 3)) return 0;
        var rect = draw.Rect;
        int centerY = (rect.Top + rect.Bottom) / 2;
        bool thumb = draw.Item == 2, active = (draw.State & 0x41) != 0;
        if (thumb)
        {
            int centerX = (rect.Left + rect.Right) / 2;
            rect.Left = centerX - Px(4); rect.Right = rect.Left + Px(8);
            rect.Top = centerY - Px(9); rect.Bottom = rect.Top + Px(18);
        }
        else { rect.Top = centerY - Px(1.5); rect.Bottom = rect.Top + Px(3); }
        nint brush = Native.GetStockObject(18); // DC_BRUSH
        Native.SetDCBrushColor(draw.DC, thumb ? (active ? 0xe8e8e8u : 0xf0f0f0u) : 0xe9e9e9u);
        Native.FillRect(draw.DC, rect, brush);
        Native.SetDCBrushColor(draw.DC, thumb ? 0xa0a0a0u : 0xd1d1d1u);
        Native.FrameRect(draw.DC, rect, brush);
        if (thumb && (draw.State & 0x10) != 0)
        {
            rect.Left -= 2; rect.Top -= 2; rect.Right += 2; rect.Bottom += 2;
            Native.DrawFocusRect(draw.DC, rect);
        }
        return 4; // keep native input/accessibility; replace only the slider's paint
    }
    public override void Close()
    {
        if (closed) return;
        closed = true;
        controller.Changed -= Refresh;
        controller.CatalogChanged -= ReloadBallMenu;
        controller.EmergencyRestore();
        base.Close();
        Native.DeleteObject(font);
        Native.DeleteObject(smallFont);
        Native.DeleteObject(hintFont);
        Closed?.Invoke();
    }
}
