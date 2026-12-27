using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Nisuach
{
    /// Records the default microphone as 16 kHz, 16-bit, mono (waveIn from winmm.dll, no extra libraries).
    /// The audio exists only in memory; Stop() returns it as the bytes of a WAV file.
    static class Recorder
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WAVEFORMATEX
        {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr hwi, uint device, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr hwi);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetErrorText(int err, StringBuilder text, int len);

        const uint WAVE_MAPPER = 0xFFFFFFFF;
        const uint WHDR_DONE = 1;
        const int Buffers = 8, BufferBytes = 3200;   // 8 x 0.1 s

        static readonly int HdrSize = Marshal.SizeOf(typeof(WAVEHDR));
        static readonly int OffBytes = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwBytesRecorded");
        static readonly int OffFlags = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags");

        static IntPtr dev;
        static IntPtr[] hdrs;
        static IntPtr[] bufs;
        static MemoryStream pcm;
        static Thread pump;
        static volatile bool running;
        static DateTime startedAt;

        public static bool Active { get { return running; } }
        public static double Seconds { get { return running ? (DateTime.UtcNow - startedAt).TotalSeconds : 0; } }

        static string Err(int code)
        {
            var sb = new StringBuilder(200);
            return waveInGetErrorText(code, sb, sb.Capacity) == 0 ? sb.ToString() : "waveIn error " + code;
        }

        /// null on success, else a short reason.
        public static string Start()
        {
            if (running) return null;
            var f = new WAVEFORMATEX
            {
                wFormatTag = 1, nChannels = 1, nSamplesPerSec = 16000, nAvgBytesPerSec = 32000,
                nBlockAlign = 2, wBitsPerSample = 16, cbSize = 0
            };
            int e = waveInOpen(out dev, WAVE_MAPPER, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (e != 0) return Err(e);

            pcm = new MemoryStream();
            pumpNext = 0;
            hdrs = new IntPtr[Buffers];
            bufs = new IntPtr[Buffers];
            for (int i = 0; i < Buffers; i++)
            {
                bufs[i] = Marshal.AllocHGlobal(BufferBytes);
                hdrs[i] = Marshal.AllocHGlobal(HdrSize);
                var h = new WAVEHDR { lpData = bufs[i], dwBufferLength = BufferBytes };
                Marshal.StructureToPtr(h, hdrs[i], false);
                waveInPrepareHeader(dev, hdrs[i], HdrSize);
                waveInAddBuffer(dev, hdrs[i], HdrSize);
            }
            e = waveInStart(dev);
            if (e != 0) { string m = Err(e); Release(); return m; }

            running = true;
            startedAt = DateTime.UtcNow;
            pump = new Thread(Pump) { IsBackground = true };
            pump.Start();
            return null;
        }

        /// Copies finished buffers (in order) into pcm and hands them back to the driver.
        static int pumpNext;

        static void Pump()
        {
            while (running)
            {
                if (!Drain(ref pumpNext)) Thread.Sleep(20);
            }
        }

        static bool Drain(ref int next)
        {
            bool any = false;
            while ((unchecked((uint)Marshal.ReadInt32(hdrs[next], OffFlags)) & WHDR_DONE) != 0)
            {
                int n = Marshal.ReadInt32(hdrs[next], OffBytes);
                if (n > 0)
                {
                    var tmp = new byte[n];
                    Marshal.Copy(bufs[next], tmp, 0, n);
                    lock (pcm) pcm.Write(tmp, 0, n);
                }
                Marshal.WriteInt32(hdrs[next], OffBytes, 0);
                if (running) waveInAddBuffer(dev, hdrs[next], HdrSize);
                else Marshal.WriteInt32(hdrs[next], OffFlags, Marshal.ReadInt32(hdrs[next], OffFlags) & ~(int)WHDR_DONE);
                next = (next + 1) % Buffers;
                any = true;
                if (!running && n == 0) break;
            }
            return any;
        }

        static void Release()
        {
            if (dev != IntPtr.Zero)
            {
                for (int i = 0; hdrs != null && i < hdrs.Length; i++)
                    if (hdrs[i] != IntPtr.Zero) waveInUnprepareHeader(dev, hdrs[i], HdrSize);
                waveInClose(dev);
                dev = IntPtr.Zero;
            }
            for (int i = 0; hdrs != null && i < hdrs.Length; i++)
            {
                if (hdrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrs[i]);
                if (bufs[i] != IntPtr.Zero) Marshal.FreeHGlobal(bufs[i]);
            }
            hdrs = null; bufs = null;
        }

        public static void Cancel()
        {
            string ignore;
            if (running) Stop(out ignore);
        }

        /// The recording as a WAV file's bytes, or null (with the reason in error).
        public static byte[] Stop(out string error)
        {
            error = null;
            if (!running) { error = "לא הייתה הקלטה"; return null; }
            try
            {
                running = false;
                if (pump != null) pump.Join(500);
                waveInStop(dev);      // the partly filled buffer is returned as DONE
                waveInReset(dev);
                // the pump has stopped: collect what is left, in order, from where it stopped
                Drain(ref pumpNext);

                byte[] data; lock (pcm) data = pcm.ToArray();
                var wav = new MemoryStream(44 + data.Length);
                var w = new BinaryWriter(wav);
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data.Length); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data.Length); w.Write(data);
                return wav.ToArray();
            }
            catch (Exception ex) { error = ex.Message; return null; }
            finally { Release(); }
        }

    }
}
