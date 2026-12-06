using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopDance;

/// <summary>Test mode only: play a short synthetic kick on the endpoint under test.</summary>
internal sealed unsafe class NativeTestTone : IDisposable
{
    readonly ManualResetEventSlim stop = new(), ready = new();
    Thread? thread;
    Exception? error;
    public bool EndpointMuted { get; private set; }
    public float EndpointVolume { get; private set; }
    public bool Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "native-audio-test-render" };
        thread.Start();
        return ready.Wait(10000) && error == null;
    }
    static nint Slot(nint p, int n) => (*(nint**)p)[n];
    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void Release(nint p) { if (p != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(p, 2))(p); }
    void Loop()
    {
        nint enumerator = 0, device = 0, client = 0, render = 0, format = 0, volume = 0;
        bool apartment = false, started = false;
        try
        {
            Check(Native.CoInitializeEx(0, 0)); apartment = true;
            Check(Native.CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1,
                new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), out enumerator));
            Check(((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Slot(enumerator, 4))(enumerator, 0, 1, &device));
            Guid volumeIid = new("5CDF2C82-841E-4546-9722-0CF74078229A");
            int volumeHr = ((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Slot(device, 3))(device, &volumeIid, 23, 0, &volume);
            if (volumeHr >= 0)
            {
                float level = 0; int mute = 0;
                ((delegate* unmanaged[Stdcall]<nint, float*, int>)Slot(volume, 9))(volume, &level);
                ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(volume, 15))(volume, &mute);
                EndpointMuted = mute != 0;
                EndpointVolume = level;
                Log.Write("音频测试：设备音量 " + level + "，静音 " + mute);
            }
            Guid iid = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Slot(device, 3))(device, &iid, 23, 0, &client));
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(client, 8))(client, &format));
            int channels = (ushort)Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4);
            int block = (ushort)Marshal.ReadInt16(format, 12), bits = (ushort)Marshal.ReadInt16(format, 14);
            int tag = (ushort)Marshal.ReadInt16(format, 0);
            if (tag == 0xfffe) tag = Marshal.ReadInt32(format, 24);
            if (!(tag == 3 && bits == 32) && !(tag == 1 && (bits == 16 || bits == 24 || bits == 32)))
                throw new NotSupportedException("Test render format " + tag + "/" + bits);
            Check(((delegate* unmanaged[Stdcall]<nint, int, uint, long, long, nint, nint, int>)Slot(client, 3))
                (client, 0, 0, 1000000, 0, format, 0));
            uint capacity = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(client, 4))(client, &capacity));
            iid = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(client, 14))(client, &iid, &render));
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(client, 10))(client));
            started = true; ready.Set();
            long sample = 0;
            while (!stop.Wait(10))
            {
                uint padding = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(client, 6))(client, &padding));
                uint frames = capacity - padding;
                if (frames == 0) continue;
                byte* data = null;
                Check(((delegate* unmanaged[Stdcall]<nint, uint, byte**, int>)Slot(render, 3))(render, frames, &data));
                for (int i = 0; i < frames; i++, sample++)
                {
                    double t = (double)sample / rate % (60.0 / 128);
                    float value = (float)(0.12 * Math.Exp(-t / 0.09) * Math.Sin(2 * Math.PI * 100 * t));
                    for (int ch = 0; ch < channels; ch++)
                    {
                        byte* p = data + i * block + ch * (bits / 8);
                        if (tag == 3) *(float*)p = value;
                        else if (bits == 16) *(short*)p = (short)(value * short.MaxValue);
                        else if (bits == 32) *(int*)p = (int)(value * int.MaxValue);
                        else
                        {
                            int integer = (int)(value * 8388607);
                            p[0] = (byte)integer; p[1] = (byte)(integer >> 8); p[2] = (byte)(integer >> 16);
                        }
                    }
                }
                Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Slot(render, 4))(render, frames, 0));
            }
        }
        catch (Exception ex) { error = ex; Log.Write("音频测试播放失败：" + ex); }
        finally
        {
            ready.Set();
            if (started) ((delegate* unmanaged[Stdcall]<nint, int>)Slot(client, 11))(client);
            Marshal.FreeCoTaskMem(format); Release(volume); Release(render); Release(client); Release(device); Release(enumerator);
            if (apartment) Native.CoUninitialize();
        }
    }
    public void Dispose()
    {
        stop.Set();
        if (thread != null) { thread.Join(10000); thread = null; }
    }
}
