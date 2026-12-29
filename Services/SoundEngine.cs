using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace FlowDesk.Services;

public enum Sound { Start, Pause, OneMinuteLeft, SessionDone, BreakOver, Pearl, Turn, Click, Open, Shut }

/// <summary>
/// Synthesises and mixes every sound at runtime, so the app ships no audio files. Sounds can
/// overlap (falling pearls do). The audio device is only held open while something is playing.
/// Sound is a nicety: a missing or busy device must never disturb the timer.
/// </summary>
public static class SoundEngine
{
    public const int Rate = 44100;
    private const int BlockFrames = 512;
    private const int BlockCount = 4;
    private const int MaxVoices = 48;

    public static bool SessionSounds = true;
    public static bool ClickSounds = true;
    public static bool FocusSounds;
    public static double Volume = 0.6;

    private sealed class Voice
    {
        public required float[] Samples;
        public float Gain;
        public int Position;
    }

    private static readonly object Gate = new();
    private static readonly List<Voice> Voices = new();
    private static readonly Dictionary<Sound, float[]> Cache = new();
    private static readonly float[]?[] Clinks = new float[5][];
    private static readonly double[] ClinkNotes = { 1568, 1760, 2093, 2349, 2637 };
    private static readonly AutoResetEvent Wake = new(false);
    private static Thread? _thread;
    private static long _lastClink;
    private static int _clinkIndex;

    /// <summary>Plays a sound if its switch is on. <paramref name="preview"/> ignores the switch.</summary>
    public static void Play(Sound sound, bool preview = false)
    {
        if (IsOn(sound) || preview) Add(Build(sound), 1);
    }

    /// <summary>Whether the switch for a sound is on.</summary>
    public static bool IsOn(Sound sound) => sound switch
    {
        Sound.Click or Sound.Open or Sound.Shut => ClickSounds,
        Sound.Pearl or Sound.OneMinuteLeft => FocusSounds, // the only ones that play by themselves mid-session
        _ => SessionSounds
    };

    /// <summary>A pearl touching glass or another pearl, louder the harder it lands.</summary>
    public static void Clink(double speed)
    {
        if (!FocusSounds || speed < 150) return;
        var now = Environment.TickCount64;
        if (now - _lastClink < 45) return;
        _lastClink = now;
        var hard = Math.Min(1, speed / 700);
        _clinkIndex = (_clinkIndex + 1 + (int)(now % 3)) % Clinks.Length;
        float[] samples;
        lock (Gate)
        {
            samples = Clinks[_clinkIndex] ??= Notes(0.45, (ClinkNotes[_clinkIndex], 0, 0.36, 1));
        }

        Add(samples, (float)(0.012 + 0.05 * hard));
    }

    /// <summary>The dry samples for a sound. Pure: same input, same output.</summary>
    public static float[] Build(Sound sound)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(sound, out var known)) return known;
            var built = sound switch
            {
                Sound.Start => Notes(1.2, (392, 0, .5, .3), (587.3, .09, .6, .3), (784, .18, .9, .32)),
                Sound.Pause => Notes(0.9, (587.3, 0, .4, .26), (392, .1, .7, .26)),
                Sound.OneMinuteLeft => Notes(1.2, (784, 0, .7, .22), (784, .26, .9, .22)),
                Sound.SessionDone => Notes(2.9, (392, 0, 1.4, .3), (493.9, .14, 1.4, .28), (587.3, .28, 1.5, .28), (784, .42, 2.2, .34), (1174.7, .6, 2.2, .14)),
                Sound.BreakOver => Notes(1.9, (587.3, 0, .8, .28), (784, .16, .9, .28), (880, .32, 1.5, .28)),
                Sound.Pearl => Notes(0.75, (1568, 0, .7, .16), (2349, .012, .4, .05)),
                Sound.Turn => Air(160, 620, 1.2, .5),
                Sound.Click => Notes(0.12, (1174.7, 0, .09, .12)),
                Sound.Open => Mix(Notes(0.28, (587.3, 0, .16, .07)), Air(500, 2600, .26, .16)),
                _ => Mix(Notes(0.28, (440, 0, .16, .07)), Air(2400, 450, .22, .14))
            };
            return Cache[sound] = built;
        }
    }

    /// <summary>Renders a sound through the full mixer without a device, for the self-tests.</summary>
    public static short[] RenderOffline(Sound sound, double seconds, double volume)
    {
        var voices = new List<Voice> { new() { Samples = Build(sound), Gain = 1 } };
        var room = new Room();
        var output = new short[(int)(Rate * seconds) / BlockFrames * BlockFrames * 2];
        for (var at = 0; at < output.Length; at += BlockFrames * 2)
        {
            Fill(voices, room, output.AsSpan(at, BlockFrames * 2), volume);
        }

        return output;
    }

    // A soft mallet: a sine with two quiet overtones that die away faster than the note itself.
    private static float[] Notes(double seconds, params (double Hz, double At, double Length, double Level)[] notes)
    {
        var samples = new float[(int)(Rate * seconds)];
        Span<(double Multiple, double Level)> partials = stackalloc[] { (1.0, 1.0), (2.0, .22), (3.98, .09) };
        foreach (var note in notes)
        {
            for (var p = 0; p < partials.Length; p++)
            {
                var length = note.Length / (p * 1.4 + 1);
                var level = note.Level * partials[p].Level;
                var fall = Math.Log(level / 1e-4) / length;
                var step = 2 * Math.PI * note.Hz * partials[p].Multiple / Rate;
                var start = (int)(note.At * Rate);
                var count = Math.Min((int)(length * Rate), samples.Length - start);
                for (var i = 0; i < count; i++)
                {
                    var t = (double)i / Rate;
                    samples[start + i] += (float)(level * Math.Min(1, t / .006) * Math.Exp(-fall * t) * Math.Sin(step * i));
                }
            }
        }

        return samples;
    }

    // Breath of air: noise through a band-pass filter that sweeps from one pitch to another.
    private static float[] Air(double from, double to, double seconds, double level)
    {
        var samples = new float[(int)(Rate * seconds)];
        var random = new Random(7);
        double low = 0, band = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var q = (double)i / samples.Length;
            var f = 2 * Math.Sin(Math.PI * from * Math.Pow(to / from, q) / Rate);
            low += f * band;
            var high = random.NextDouble() * 2 - 1 - low - band / .9;
            band += f * high;
            samples[i] = (float)(band * level * Math.Pow(Math.Sin(Math.PI * q), 2) * .5);
        }

        return samples;
    }

    private static float[] Mix(float[] a, float[] b)
    {
        var sum = new float[Math.Max(a.Length, b.Length)];
        for (var i = 0; i < a.Length; i++) sum[i] = a[i];
        for (var i = 0; i < b.Length; i++) sum[i] += b[i];
        return sum;
    }

    private static void Add(float[] samples, float gain)
    {
        lock (Gate)
        {
            if (Volume <= 0 || Voices.Count >= MaxVoices) return;
            Voices.Add(new Voice { Samples = samples, Gain = gain });
            if (_thread == null)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
        }

        Wake.Set();
    }

    private static void Fill(List<Voice> voices, Room room, Span<short> output, double volume)
    {
        for (var i = 0; i < output.Length; i += 2)
        {
            float dry = 0;
            for (var v = voices.Count - 1; v >= 0; v--)
            {
                var voice = voices[v];
                dry += voice.Samples[voice.Position++] * voice.Gain;
                if (voice.Position >= voice.Samples.Length) voices.RemoveAt(v);
            }

            room.Next(dry, out var left, out var right);
            output[i] = Limit((dry + left) * volume);
            output[i + 1] = Limit((dry + right) * volume);
        }
    }

    // Tanh rounds off rare peaks when many sounds overlap, instead of clipping harshly.
    private static short Limit(double x) => (short)(Math.Tanh(x) * 32000);

    /// <summary>A small reverb: four echoing combs smoothed by an all-pass, slightly different per ear.</summary>
    private sealed class Room
    {
        private static readonly int[] Lengths = { 1557, 1617, 1491, 1422 };
        private readonly float[][] _combs = new float[8][];
        private readonly float[][] _passes = { new float[556], new float[579] };
        private readonly int[] _at = new int[8];
        private readonly int[] _passAt = new int[2];
        private readonly float[] _soft = new float[8];

        public Room()
        {
            for (var i = 0; i < 8; i++) _combs[i] = new float[Lengths[i % 4] + (i > 3 ? 23 : 0)];
        }

        public void Next(float dry, out float left, out float right)
        {
            left = Side(dry, 0);
            right = Side(dry, 1);
        }

        private float Side(float dry, int side)
        {
            float sum = 0;
            for (var i = side * 4; i < side * 4 + 4; i++)
            {
                var line = _combs[i];
                var echo = line[_at[i]];
                _soft[i] = echo * .75f + _soft[i] * .25f;
                line[_at[i]] = dry + _soft[i] * .74f;
                if (++_at[i] == line.Length) _at[i] = 0;
                sum += echo;
            }

            var pass = _passes[side];
            var old = pass[_passAt[side]];
            pass[_passAt[side]] = sum + old * .5f;
            if (++_passAt[side] == pass.Length) _passAt[side] = 0;
            return (old - sum * .5f) * .055f;
        }
    }

    private static void Loop()
    {
        while (true)
        {
            Wake.WaitOne();
            try { PlayUntilQuiet(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or OutOfMemoryException) { }

            // No device, or it went away: drop what is queued rather than replaying it later.
            lock (Gate) Voices.Clear();
        }
    }

    private static void PlayUntilQuiet()
    {
        var format = new WaveFormat
        {
            Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, BlockAlign = 4, Bits = 16
        };
        using var done = new AutoResetEvent(false);
        if (waveOutOpen(out var device, -1, ref format, done.SafeWaitHandle.DangerousGetHandle(), 0, 0x50000) != 0) return;

        var headerSize = Marshal.SizeOf<WaveHeader>();
        var bytes = BlockFrames * 4;
        var headers = Marshal.AllocHGlobal(headerSize * BlockCount);
        var data = Marshal.AllocHGlobal(bytes * BlockCount);
        var block = new short[BlockFrames * 2];
        var room = new Room();
        try
        {
            for (var i = 0; i < BlockCount; i++)
            {
                Marshal.StructureToPtr(new WaveHeader { Data = data + i * bytes, Length = (uint)bytes }, headers + i * headerSize, false);
                waveOutPrepareHeader(device, headers + i * headerSize, headerSize);
                Submit(i);
            }

            var quiet = 0;
            var next = 0;
            while (quiet < Rate * 2 / BlockFrames)
            {
                if (!done.WaitOne(1000)) return;
                while ((Marshal.PtrToStructure<WaveHeader>(headers + next * headerSize).Flags & 1) != 0)
                {
                    lock (Gate) quiet = Voices.Count == 0 ? quiet + 1 : 0;
                    if (!Submit(next)) return;
                    next = (next + 1) % BlockCount;
                }
            }
        }
        finally
        {
            waveOutReset(device);
            for (var i = 0; i < BlockCount; i++) waveOutUnprepareHeader(device, headers + i * headerSize, headerSize);
            waveOutClose(device);
            Marshal.FreeHGlobal(headers);
            Marshal.FreeHGlobal(data);
        }

        bool Submit(int i)
        {
            lock (Gate) Fill(Voices, room, block, Volume);
            Marshal.Copy(block, 0, data + i * bytes, block.Length);
            return waveOutWrite(device, headers + i * headerSize, headerSize) == 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort BlockAlign, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint Length, Recorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, int id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr device);
}
