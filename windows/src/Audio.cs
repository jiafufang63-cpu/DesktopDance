using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopDance;

/// <summary>WASAPI loopback on a dedicated MTA, with explicit vtables (no built-in COM interop).</summary>
public sealed unsafe class SystemAudioCapture
{
    readonly BeatAnalyzer analyzer;
    readonly object gate = new();
    readonly ManualResetEventSlim stop = new(false), initialized = new(false);
    Thread? thread;
    volatile bool running;
    Msg? error;
    string deviceName = "";
    double lastSound = -100;
    public SystemAudioCapture(BeatAnalyzer analyzer) { this.analyzer = analyzer; }
    public bool Running => running;
    public bool Hearing => Clock.Now - Volatile.Read(ref lastSound) < 4;
    public string DeviceName => Volatile.Read(ref deviceName);
    public Msg? Start()
    {
        lock (gate)
        {
            if (thread != null) return error;
            initialized.Reset(); stop.Reset(); error = null;
            thread = new Thread(Loop) { IsBackground = true, Name = "native-wasapi-loopback" };
            thread.Start();
            if (!initialized.Wait(10000)) return new Msg("连接声卡超时", "Audio initialization timed out");
            return error;
        }
    }
    public void Stop()
    {
        lock (gate)
        {
            stop.Set();
            // The same COM apartment must release all audio interfaces before a restart.
            if (thread != null && !thread.Join(10000))
                throw new TimeoutException("WASAPI worker did not stop within 10 seconds");
            thread = null;
        }
    }
    static nint Slot(nint p, int index) => (*(nint**)p)[index];
    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void Release(nint p) { if (p != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(p, 2))(p); }
    static nint Endpoint(nint enumerator)
    {
        nint device = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Slot(enumerator, 4))(enumerator, 0, 1, &device));
        return device;
    }
    static string DeviceId(nint device)
    {
        nint text = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(device, 5))(device, &text));
        try { return Marshal.PtrToStringUni(text) ?? ""; }
        finally { Marshal.FreeCoTaskMem(text); }
    }
    void Loop()
    {
        int hr = Native.CoInitializeEx(0, 0); // COINIT_MULTITHREADED
        if (hr < 0)
        {
            error = new Msg("无法初始化音频 COM", "Could not initialize audio COM");
            initialized.Set(); return;
        }
        try
        {
            while (!stop.IsSet)
            {
                try { Capture(); }
                catch (Exception ex)
                {
                    error = new Msg(ex.Message, ex.Message);
                    Log.Write("原生 WASAPI：" + ex.Message);
                }
                finally { running = false; initialized.Set(); }
                if (stop.Wait(3000)) break;
            }
        }
        finally { Native.CoUninitialize(); }
    }
    void Capture()
    {
        nint enumerator = 0, device = 0, client = 0, capture = 0, format = 0;
        bool started = false;
        try
        {
            Check(Native.CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1,
                new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), out enumerator));
            device = Endpoint(enumerator);
            string id = DeviceId(device);
            Volatile.Write(ref deviceName, id);
            Guid iid = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Slot(device, 3))(device, &iid, 23, 0, &client));
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(client, 8))(client, &format));
            int channels = (ushort)Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4);
            int block = (ushort)Marshal.ReadInt16(format, 12), bits = (ushort)Marshal.ReadInt16(format, 14);
            int tag = (ushort)Marshal.ReadInt16(format, 0);
            if (tag == 0xfffe)
            {
                if ((ushort)Marshal.ReadInt16(format, 16) < 22) throw new NotSupportedException("Invalid WAVEFORMATEXTENSIBLE");
                Guid subtype = Marshal.PtrToStructure<Guid>(format + 24);
                if (subtype == new Guid("00000003-0000-0010-8000-00aa00389b71")) tag = 3;
                else if (subtype == new Guid("00000001-0000-0010-8000-00aa00389b71")) tag = 1;
                else throw new NotSupportedException("Unsupported audio subtype " + subtype);
            }
            if (channels <= 0 || rate <= 0 || block != channels * (bits / 8) ||
                !((tag == 3 && bits == 32) || (tag == 1 && (bits == 16 || bits == 24 || bits == 32))))
                throw new NotSupportedException("Unsupported audio format: tag=" + tag + ", bits=" + bits);
            Check(((delegate* unmanaged[Stdcall]<nint, int, uint, long, long, nint, nint, int>)Slot(client, 3))
                (client, 0, 0x20000, 1000000, 0, format, 0));
            iid = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(client, 14))(client, &iid, &capture));
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(client, 10))(client));
            started = true; running = true; error = null; initialized.Set();
            Log.Write("原生 WASAPI 回环已连接：" + rate + " Hz，" + channels + " 声道，" + bits + " bit，设备 " + id);
            double nextDeviceCheck = Clock.Now + 3;
            float[] mono = new float[8192];
            while (!stop.Wait(10))
            {
                uint packet = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(capture, 5))(capture, &packet));
                while (packet > 0 && !stop.IsSet)
                {
                    byte* data = null;
                    uint frames = 0, flags = 0;
                    Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, ulong*, ulong*, int>)Slot(capture, 3))
                        (capture, &data, &frames, &flags, null, null));
                    try
                    {
                        if (mono.Length < frames) mono = new float[checked((int)frames)];
                        float peak = 0;
                        for (int i = 0; i < frames; i++)
                        {
                            float sum = 0;
                            if ((flags & 2) == 0 && data != null)
                                for (int ch = 0; ch < channels; ch++)
                                {
                                    byte* p = data + i * block + ch * (bits / 8);
                                    float sample = tag == 3 ? *(float*)p :
                                        bits == 16 ? *(short*)p / 32768f :
                                        bits == 32 ? *(int*)p / 2147483648f :
                                        ((p[0] | p[1] << 8 | p[2] << 16) << 8 >> 8) / 8388608f;
                                    if (float.IsFinite(sample)) sum += sample;
                                }
                            mono[i] = sum / channels;
                            peak = Math.Max(peak, Math.Abs(mono[i]));
                        }
                        double now = Clock.Now;
                        if (peak > 0.0005) Volatile.Write(ref lastSound, now);
                        analyzer.Process(mono, (int)frames, rate, now - (double)frames / rate);
                    }
                    finally { Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(capture, 4))(capture, frames)); }
                    Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(capture, 5))(capture, &packet));
                }
                if (Clock.Now >= nextDeviceCheck)
                {
                    nint current = Endpoint(enumerator);
                    try { if (DeviceId(current) != id) return; }
                    finally { Release(current); }
                    nextDeviceCheck = Clock.Now + 3;
                }
            }
        }
        finally
        {
            if (started) ((delegate* unmanaged[Stdcall]<nint, int>)Slot(client, 11))(client);
            Marshal.FreeCoTaskMem(format);
            Release(capture); Release(client); Release(device); Release(enumerator);
        }
    }
}
