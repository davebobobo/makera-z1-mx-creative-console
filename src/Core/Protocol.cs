// Makera Z1 wire protocol (stock firmware, through the machine's ESP32 Wi-Fi bridge on TCP 2222).
// Ported from jimmyvegas29/makera-z1-pendant (MIT), python/z1proto.py and link/StatusParser.kt.
//
// Frame:  86 68 | len u16 BE | type u8 | payload | crc u16 BE | 55 AA
//   len = 1 (type) + payload + 2 (crc)
//   crc = CRC-16/XMODEM (poly 0x1021, init 0) over len(2) + type + payload
//   Test vector: type 0x71, no payload -> 86 68 00 03 71 3b e5 55 aa
// One 0xA2 frame = one command line (no newline). 0xA1 = one real-time byte.
// Discovery: the machine broadcasts "name,ip,port,busy,state" on UDP 3333.

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public static class Frame
    {
        public const Int32 TcpPort = 2222;
        public const Int32 UdpDiscoveryPort = 3333;

        public const Byte CtrlSingle = 0xA1;   // one real-time byte
        public const Byte CtrlMulti = 0xA2;    // one command line
        public const Byte FirmVer = 0x71;
        public const Byte StatusRes = 0x81;
        public const Byte DiagRes = 0x82;
        public const Byte NormalInfo = 0x90;

        public const Byte RtStatus = (Byte)'?';
        public const Byte RtHold = (Byte)'!';
        public const Byte RtResume = (Byte)'~';
        public const Byte RtHalt = 0x18;        // Ctrl-X: halt, machine goes to Alarm, needs $X

        private static readonly UInt16[] Table = BuildTable();

        private static UInt16[] BuildTable()
        {
            var t = new UInt16[256];
            for (var i = 0; i < 256; i++)
            {
                var c = i << 8;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 0x8000) != 0 ? (c << 1) ^ 0x1021 : c << 1;
                }
                t[i] = (UInt16)(c & 0xFFFF);
            }
            return t;
        }

        public static UInt16 Crc16(Byte[] data, Int32 offset, Int32 count)
        {
            var c = 0;
            for (var i = offset; i < offset + count; i++)
            {
                c = ((c << 8) & 0xFFFF) ^ Table[((c >> 8) ^ data[i]) & 0xFF];
            }
            return (UInt16)c;
        }

        public static Byte[] Build(Byte type, Byte[] payload = null)
        {
            payload ??= Array.Empty<Byte>();
            var len = payload.Length + 3;
            var f = new Byte[2 + 2 + 1 + payload.Length + 2 + 2];
            f[0] = 0x86; f[1] = 0x68;
            f[2] = (Byte)(len >> 8); f[3] = (Byte)len;
            f[4] = type;
            Buffer.BlockCopy(payload, 0, f, 5, payload.Length);
            var crc = Crc16(f, 2, 3 + payload.Length);
            var p = 5 + payload.Length;
            f[p] = (Byte)(crc >> 8); f[p + 1] = (Byte)crc;
            f[p + 2] = 0x55; f[p + 3] = 0xAA;
            return f;
        }

        public static Byte[] Line(String line) => Build(CtrlMulti, Encoding.ASCII.GetBytes(line));

        public static Byte[] Rt(Byte ch) => Build(CtrlSingle, new[] { ch });
    }

    /// <summary>Byte-stream frame decoder. Feed() reports every complete, valid frame.</summary>
    public sealed class FrameDecoder
    {
        private readonly List<Byte> _buf = new List<Byte>(8192);

        public Int32 BadFrames { get; private set; }

        public void Feed(Byte[] data, Int32 count, Action<Byte, Byte[]> onFrame)
        {
            for (var i = 0; i < count; i++)
            {
                this._buf.Add(data[i]);
            }
            while (true)
            {
                var start = this.FindHeader();
                if (start < 0)
                {
                    // keep a trailing 0x86 that may start the next header
                    if (this._buf.Count > 0)
                    {
                        var last = this._buf[this._buf.Count - 1];
                        this._buf.Clear();
                        if (last == 0x86)
                        {
                            this._buf.Add(last);
                        }
                    }
                    return;
                }
                if (start > 0)
                {
                    this._buf.RemoveRange(0, start);
                }
                if (this._buf.Count < 4)
                {
                    return;
                }
                var ln = (this._buf[2] << 8) | this._buf[3];
                if (ln < 3 || ln > 8199)
                {
                    this._buf.RemoveRange(0, 2);
                    continue;
                }
                var total = 2 + 2 + ln + 2;
                if (this._buf.Count < total)
                {
                    return;
                }
                var frame = this._buf.GetRange(0, total).ToArray();
                var crc = (frame[4 + ln - 2] << 8) | frame[4 + ln - 1];
                var foot = (frame[4 + ln] << 8) | frame[4 + ln + 1];
                if (foot != 0x55AA || crc != Frame.Crc16(frame, 2, ln))
                {
                    this.BadFrames++;
                    this._buf.RemoveRange(0, 2);
                    continue;
                }
                var type = frame[4];
                var payload = new Byte[ln - 3];
                Buffer.BlockCopy(frame, 5, payload, 0, payload.Length);
                this._buf.RemoveRange(0, total);
                onFrame(type, payload);
            }
        }

        private Int32 FindHeader()
        {
            for (var i = 0; i + 1 < this._buf.Count; i++)
            {
                if (this._buf[i] == 0x86 && this._buf[i + 1] == 0x68)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    public sealed class MachineStatus
    {
        public String State { get; set; } = "?";
        public Double[] MPos { get; set; } = Array.Empty<Double>();
        public Double[] WPos { get; set; } = Array.Empty<Double>();
        public Double? FeedActual { get; set; }
        public Double? FeedOverride { get; set; }
        /// <summary>A job file is playing (|P: line, percent, seconds|).</summary>
        public Boolean JobRunning { get; set; }
        public Int32? Halt { get; set; }
        public String Raw { get; set; } = "";
        /// <summary>Environment.TickCount64 when received.</summary>
        public Int64 AtMs { get; set; }

        public Boolean IsIdle => this.State.Equals("Idle", StringComparison.OrdinalIgnoreCase);
        public Boolean IsAlarm => this.State.Equals("Alarm", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Standing still: Idle, or Run with nothing moving. The Z1 reports Run the whole time the
        /// spindle turns, so "Run, no job, actual feed 0" means the spindle is on and the axes are still.
        /// </summary>
        public Boolean Stationary => this.IsIdle ||
            (this.State.Equals("Run", StringComparison.OrdinalIgnoreCase) && !this.JobRunning && this.FeedActual == 0.0);

        public static MachineStatus Parse(String text, Int64 atMs)
        {
            var s = text.IndexOf('<');
            var e = s < 0 ? -1 : text.IndexOf('>', s + 1);
            if (s < 0 || e < 0)
            {
                return null;
            }
            var parts = text.Substring(s + 1, e - s - 1).Split('|');
            var st = new MachineStatus { State = parts[0], Raw = text, AtMs = atMs };
            for (var i = 1; i < parts.Length; i++)
            {
                var p = parts[i];
                var c = p.IndexOf(':');
                if (c < 0)
                {
                    continue;
                }
                var k = p.Substring(0, c);
                var v = p.Substring(c + 1).Split(',');
                switch (k)
                {
                    case "MPos": st.MPos = Nums(v); break;
                    case "WPos": st.WPos = Nums(v); break;
                    case "F":
                        st.FeedActual = Num(v, 0);
                        st.FeedOverride = Num(v, 2);
                        break;
                    case "P":
                        // The Wi-Fi board has a canned fallback status with P:1234,50,1200: not a real job.
                        if (v.Length >= 3 && !(v[0].Trim() == "1234" && v[1].Trim() == "50" && v[2].Trim() == "1200"))
                        {
                            st.JobRunning = true;
                        }
                        break;
                    case "H":
                        st.Halt = (Int32?)Num(v, 0);
                        break;
                }
            }
            if (st.WPos.Length == 0)
            {
                st.WPos = st.MPos;
            }
            return st;
        }

        private static Double? Num(String[] v, Int32 i) =>
            i < v.Length && Double.TryParse(v[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (Double?)null;

        private static Double[] Nums(String[] v)
        {
            var list = new List<Double>(v.Length);
            foreach (var x in v)
            {
                if (Double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                {
                    list.Add(d);
                }
            }
            return list.ToArray();
        }
    }

    public sealed class DiscoveredMachine
    {
        public String Name { get; set; }
        public String Ip { get; set; }
        public Int32 Port { get; set; }

        /// <summary>Parses the UDP broadcast "name,ip,port,busy,state" (the Makera app strips any &lt;...&gt;).</summary>
        public static DiscoveredMachine Parse(String text)
        {
            var t = text.Replace("\0", "").Trim().Trim('<', '>').Trim();
            var parts = t.Split(',');
            if (parts.Length < 2 || parts[1].Trim().Length == 0)
            {
                return null;
            }
            var port = Frame.TcpPort;
            if (parts.Length > 2 && Int32.TryParse(parts[2].Trim(), out var p))
            {
                port = p;
            }
            return new DiscoveredMachine { Name = parts[0].Trim(), Ip = parts[1].Trim(), Port = port };
        }
    }

    /// <summary>Soft limits in machine coordinates. Max is fixed at -1 by the firmware.</summary>
    public sealed class SoftLimits
    {
        public Boolean Enabled { get; set; } = true;
        public Dictionary<Char, Double?> Min { get; } = new Dictionary<Char, Double?>();
        public Dictionary<Char, Double?> Max { get; } = new Dictionary<Char, Double?>();
        public String Source { get; set; } = "built-in";

        /// <summary>The Z1's own (its config.txt, and the -1 max the firmware uses). The fallback.</summary>
        public static SoftLimits Z1()
        {
            var s = new SoftLimits();
            s.Min['X'] = -207.0; s.Min['Y'] = -206.0; s.Min['Z'] = -102.0;
            s.Max['X'] = -1.0; s.Max['Y'] = -1.0; s.Max['Z'] = -1.0;
            return s;
        }

        public static Boolean IsHead(String line) => line.IndexOf("Soft endstops are", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Parses a whole M211 report (its lines joined), e.g.
        /// "Soft endstops are Enabled,X min = -207.000,X max = -1.000,...". Null if it says nothing about any axis.
        /// </summary>
        public static SoftLimits Parse(String report)
        {
            if (!IsHead(report))
            {
                return null;
            }
            var any = false;
            var z1 = Z1();
            var s = new SoftLimits
            {
                Enabled = report.IndexOf("Soft endstops are Enabled", StringComparison.OrdinalIgnoreCase) >= 0,
                Source = "M211",
            };
            foreach (var a in "XYZ")
            {
                var mn = Find(report, $"{a} min = ");
                var mx = Find(report, $"{a} max = ");
                any |= mn.HasValue || mx.HasValue || report.Contains($"{a} min is disabled") || report.Contains($"{a} max is disabled");
                s.Min[a] = mn ?? (report.Contains($"{a} min is disabled") ? null : z1.Min[a]);
                s.Max[a] = mx ?? (report.Contains($"{a} max is disabled") ? null : z1.Max[a]);
            }
            return any ? s : null;
        }

        private static Double? Find(String text, String key)
        {
            var i = text.IndexOf(key, StringComparison.Ordinal);
            if (i < 0)
            {
                return null;
            }
            i += key.Length;
            var j = i;
            while (j < text.Length && (Char.IsDigit(text[j]) || text[j] == '.' || text[j] == '-' || text[j] == '+'))
            {
                j++;
            }
            return Double.TryParse(text.Substring(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (Double?)null;
        }

        public override String ToString()
        {
            var sb = new StringBuilder(this.Enabled ? "" : "off in firmware; ");
            foreach (var a in "XYZ")
            {
                sb.Append($"{a} {Fmt(this.Min[a])}..{Fmt(this.Max[a])} ");
            }
            return sb.Append('(').Append(this.Source).Append(')').ToString();
        }

        private static String Fmt(Double? d) => d.HasValue ? d.Value.ToString("0.0", CultureInfo.InvariantCulture) : "none";
    }

    public static class Gcode
    {
        public static String F4(Double v)
        {
            var s = Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }

        /// <summary>
        /// One jog move to a machine position. G53 applies to its own line only, so a jog never changes
        /// the machine's modal state (no G91 is left behind if the link drops mid-jog).
        /// </summary>
        public static String JogTo(Char axis, Double machinePos, Double feedMmMin) =>
            $"G53G1{axis}{F4(machinePos)}F{Math.Round(feedMmMin).ToString("0", CultureInfo.InvariantCulture)}";

        public static String ZeroAxes(String axes)
        {
            var sb = new StringBuilder("G10L20P0");
            foreach (var a in axes)
            {
                sb.Append(a).Append('0');
            }
            return sb.ToString();
        }
    }
}
