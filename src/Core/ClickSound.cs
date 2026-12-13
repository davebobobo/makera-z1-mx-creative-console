// Audible "detents" for the handwheel: a short click per step that went to the machine, a dull
// thud when clicks were thrown away, and a double beep at a soft limit.
// macOS only: plays through AppKit's NSSound via the Objective-C runtime (no extra packages).
// The sounds are generated once as small WAV files in the plugin's data folder.
// Anything that fails here only disables the sound; jogging never depends on it.

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;

    public enum SoundKind
    {
        Click,
        Drop,
        Limit,
    }

    public sealed class ClickSound : IDisposable
    {
        private const Int32 Rate = 44100;
        private const Int32 ClickVoices = 4;

        private readonly Action<String> _log;
        private readonly BlockingCollection<SoundKind> _queue = new BlockingCollection<SoundKind>(new ConcurrentQueue<SoundKind>(), 16);
        private readonly IntPtr[] _clicks = new IntPtr[ClickVoices];
        private IntPtr _drop;
        private IntPtr _limit;
        private Int32 _nextClick;
        private Thread _thread;
        private Boolean _ready;
        private Int64 _lastClickAt;
        private Single _volume = 0.6f;
        private Boolean _volumeDirty = true;

        public ClickSound(Action<String> log = null) => this._log = log ?? (_ => { });

        public Boolean Enabled { get; set; } = true;

        public Boolean Available => this._ready;

        /// <summary>0..1</summary>
        public Single Volume
        {
            get => this._volume;
            set
            {
                this._volume = Math.Clamp(value, 0f, 1f);
                this._volumeDirty = true;
            }
        }

        public void Init(String dataDir)
        {
            if (!OperatingSystem.IsMacOS())
            {
                this._log("click sound: not macOS, sound off");
                return;
            }
            try
            {
                Directory.CreateDirectory(dataDir);
                var click = Path.Combine(dataDir, "z1-click.wav");
                var drop = Path.Combine(dataDir, "z1-drop.wav");
                var limit = Path.Combine(dataDir, "z1-limit.wav");
                File.WriteAllBytes(click, Wav(SynthClick()));
                File.WriteAllBytes(drop, Wav(SynthDrop()));
                File.WriteAllBytes(limit, Wav(SynthLimit()));
                this._thread = new Thread(() => this.Loop(click, drop, limit)) { IsBackground = true, Name = "Z1Sound" };
                this._thread.Start();
            }
            catch (Exception ex)
            {
                this._log($"click sound: {ex.Message}");
            }
        }

        public void Play(SoundKind kind)
        {
            if (!this.Enabled || this._thread == null)
            {
                return;
            }
            if (kind == SoundKind.Click)
            {
                // At most one click per 25 ms: faster than that the ear can't tell them apart anyway.
                var now = Environment.TickCount64;
                if (now - Interlocked.Read(ref this._lastClickAt) < 25)
                {
                    return;
                }
                Interlocked.Exchange(ref this._lastClickAt, now);
            }
            this._queue.TryAdd(kind);
        }

        public void Dispose()
        {
            this._queue.CompleteAdding();
        }

        private void Loop(String click, String drop, String limit)
        {
            try
            {
                NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
                var pool = ObjC.objc_autoreleasePoolPush();
                try
                {
                    for (var i = 0; i < ClickVoices; i++)
                    {
                        this._clicks[i] = LoadSound(click);
                    }
                    this._drop = LoadSound(drop);
                    this._limit = LoadSound(limit);
                }
                finally
                {
                    ObjC.objc_autoreleasePoolPop(pool);
                }
                this._ready = this._clicks[0] != IntPtr.Zero;
                this._log(this._ready ? "click sound ready" : "click sound: NSSound not available");
                if (!this._ready)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                this._log($"click sound init: {ex.Message}");
                return;
            }

            foreach (var kind in this._queue.GetConsumingEnumerable())
            {
                var pool = ObjC.objc_autoreleasePoolPush();
                try
                {
                    if (this._volumeDirty)
                    {
                        this._volumeDirty = false;
                        foreach (var s in this._clicks)
                        {
                            ObjC.SendFloat(s, ObjC.Sel("setVolume:"), this._volume);
                        }
                        ObjC.SendFloat(this._drop, ObjC.Sel("setVolume:"), this._volume);
                        ObjC.SendFloat(this._limit, ObjC.Sel("setVolume:"), this._volume);
                    }
                    var snd = kind switch
                    {
                        SoundKind.Drop => this._drop,
                        SoundKind.Limit => this._limit,
                        _ => this._clicks[this._nextClick++ % ClickVoices],
                    };
                    if (ObjC.SendBool(snd, ObjC.Sel("isPlaying")))
                    {
                        ObjC.SendBool(snd, ObjC.Sel("stop"));
                    }
                    ObjC.SendBool(snd, ObjC.Sel("play"));
                }
                catch (Exception ex)
                {
                    this._log($"click sound: {ex.Message}");
                }
                finally
                {
                    ObjC.objc_autoreleasePoolPop(pool);
                }
            }
        }

        private static IntPtr LoadSound(String path)
        {
            var cls = ObjC.objc_getClass("NSSound");
            var strCls = ObjC.objc_getClass("NSString");
            if (cls == IntPtr.Zero || strCls == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            var utf8 = Marshal.StringToCoTaskMemUTF8(path);
            try
            {
                var str = ObjC.SendPtr(ObjC.Send(strCls, ObjC.Sel("alloc")), ObjC.Sel("initWithUTF8String:"), utf8);
                var snd = ObjC.SendPtrBool(ObjC.Send(cls, ObjC.Sel("alloc")), ObjC.Sel("initWithContentsOfFile:byReference:"), str, false);
                ObjC.Send(str, ObjC.Sel("release"));
                return snd;
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }

        // ---- sound synthesis (mono 16-bit) ----

        /// <summary>A crisp mechanical tick: a noise burst and a 3.4 kHz ping, both gone in ~10 ms.</summary>
        private static Single[] SynthClick()
        {
            var n = Rate * 14 / 1000;
            var s = new Single[n];
            var rnd = new Random(7);
            for (var i = 0; i < n; i++)
            {
                var t = i / (Double)Rate;
                var env = Math.Exp(-t / 0.0016);
                var ping = Math.Sin(2 * Math.PI * 3400 * t) * Math.Exp(-t / 0.0028);
                s[i] = (Single)(0.55 * env * (rnd.NextDouble() * 2 - 1) + 0.45 * ping);
            }
            return Fade(s);
        }

        /// <summary>A dull thud: 130 Hz, about 60 ms.</summary>
        private static Single[] SynthDrop()
        {
            var n = Rate * 70 / 1000;
            var s = new Single[n];
            for (var i = 0; i < n; i++)
            {
                var t = i / (Double)Rate;
                s[i] = (Single)(0.9 * Math.Sin(2 * Math.PI * 130 * t) * Math.Exp(-t / 0.018));
            }
            return Fade(s);
        }

        /// <summary>Two short 1 kHz beeps.</summary>
        private static Single[] SynthLimit()
        {
            var n = Rate * 160 / 1000;
            var s = new Single[n];
            for (var i = 0; i < n; i++)
            {
                var t = i / (Double)Rate;
                var on = t < 0.05 || (t > 0.09 && t < 0.14);
                s[i] = on ? (Single)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)) : 0f;
            }
            return Fade(s);
        }

        private static Single[] Fade(Single[] s)
        {
            var k = Math.Min(40, s.Length / 4);
            for (var i = 0; i < k; i++)
            {
                s[s.Length - 1 - i] *= i / (Single)k;
            }
            return s;
        }

        private static Byte[] Wav(Single[] samples)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            var dataLen = samples.Length * 2;
            w.Write("RIFF"u8.ToArray());
            w.Write(36 + dataLen);
            w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray());
            w.Write(16);
            w.Write((Int16)1);
            w.Write((Int16)1);
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((Int16)2);
            w.Write((Int16)16);
            w.Write("data"u8.ToArray());
            w.Write(dataLen);
            foreach (var x in samples)
            {
                w.Write((Int16)Math.Clamp((Int32)(x * 32767), -32768, 32767));
            }
            w.Flush();
            return ms.ToArray();
        }

        private static class ObjC
        {
            private const String Lib = "/usr/lib/libobjc.A.dylib";

            [DllImport(Lib)]
            public static extern IntPtr objc_getClass(String name);

            [DllImport(Lib)]
            public static extern IntPtr sel_registerName(String name);

            [DllImport(Lib)]
            public static extern IntPtr objc_autoreleasePoolPush();

            [DllImport(Lib)]
            public static extern void objc_autoreleasePoolPop(IntPtr pool);

            [DllImport(Lib, EntryPoint = "objc_msgSend")]
            public static extern IntPtr Send(IntPtr receiver, IntPtr selector);

            [DllImport(Lib, EntryPoint = "objc_msgSend")]
            public static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

            [DllImport(Lib, EntryPoint = "objc_msgSend")]
            public static extern IntPtr SendPtrBool(IntPtr receiver, IntPtr selector, IntPtr arg, [MarshalAs(UnmanagedType.I1)] Boolean flag);

            [DllImport(Lib, EntryPoint = "objc_msgSend")]
            public static extern void SendFloat(IntPtr receiver, IntPtr selector, Single value);

            [DllImport(Lib, EntryPoint = "objc_msgSend")]
            [return: MarshalAs(UnmanagedType.I1)]
            public static extern Boolean SendBool(IntPtr receiver, IntPtr selector);

            public static IntPtr Sel(String name) => sel_registerName(name);
        }
    }
}
