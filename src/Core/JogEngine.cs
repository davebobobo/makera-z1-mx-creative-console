// Turns handwheel clicks into short jog moves.
// Ported from jimmyvegas29/makera-z1-pendant (MIT), jog/JogEngine.kt (dial path; the jog-pad
// hold mode is left out).
//
// Moves are absolute machine positions (G53 G1 X...), so a jog never leaves the machine in G91.
// A jog session starts from a machine position reported AFTER the first click, taken while the
// machine is standing still, and adds the clicks to it. Every 40 ms the clicks collected become ONE
// move. Its feed is hand speed plus a correction that keeps ~0.12 s of motion queued (Smoothie
// waits 100 ms before running a queue that was empty, so letting it run dry costs a stop).
// The lead (commanded but not yet travelled) plus waiting clicks is capped at about braking
// distance + one tick + the buffer + one click; anything beyond is DROPPED, not stored, so when the
// wheel stops (or the link drops) the axis stops within that distance.

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    public sealed class AxisLimits
    {
        public AxisLimits(Double maxRateMmMin, Double? softMin, Double? softMax)
        {
            this.MaxRateMmMin = maxRateMmMin;
            this.SoftMin = softMin;
            this.SoftMax = softMax;
        }

        public Double MaxRateMmMin { get; }
        public Double? SoftMin { get; }
        public Double? SoftMax { get; }
    }

    public sealed class JogConfig
    {
        public Int64 TickMs { get; set; } = 40;
        public Int64 HandWindowMs { get; set; } = 200;
        public Double BufferS { get; set; } = 0.12;
        public Double CorrectS { get; set; } = 0.3;
        public Int64 PositionMaxAgeMs { get; set; } = 400;
        public Double StartDelayS { get; set; } = 0.1;
        /// <summary>Clicks that can't start a jog within this long are thrown away, never stored up.</summary>
        public Int64 StartWaitMs { get; set; } = 1500;
        public Double AccelMmS2 { get; set; } = 150.0;
        public Double MinFeedMmMin { get; set; } = 5.0;
        public Boolean SoftLimitClamp { get; set; } = true;

        // Jog speed limits (mm/min, deg/min for A), below the machine's own maxima (X/Y 3000, Z 1000):
        // the faster the jog, the further the axis runs on after the wheel stops (braking + buffer).
        public const Double XyJogMax = 1500.0;
        public const Double ZJogMax = 600.0;
        public const Double AJogMax = 1800.0;

        public Dictionary<Char, AxisLimits> Limits { get; set; } = new Dictionary<Char, AxisLimits>
        {
            ['X'] = new AxisLimits(XyJogMax, -207.0, -1.0),
            ['Y'] = new AxisLimits(XyJogMax, -206.0, -1.0),
            ['Z'] = new AxisLimits(ZJogMax, -102.0, -1.0),
            ['A'] = new AxisLimits(AJogMax, null, null),
        };

        public void ApplySoftLimits(SoftLimits s)
        {
            var on = s.Enabled;
            this.Limits['X'] = new AxisLimits(XyJogMax, on ? s.Min['X'] : null, on ? s.Max['X'] : null);
            this.Limits['Y'] = new AxisLimits(XyJogMax, on ? s.Min['Y'] : null, on ? s.Max['Y'] : null);
            this.Limits['Z'] = new AxisLimits(ZJogMax, on ? s.Min['Z'] : null, on ? s.Max['Z'] : null);
        }
    }

    public sealed class JogEngine : IDisposable
    {
        public const Double PathTolerance = 0.02;
        public const Double ZSlack = 1.0;
        public const Int64 SettleMs = 600;

        private readonly MakeraLink _link;
        private readonly Action<String> _log;
        private readonly Object _clickLock = new Object();
        private readonly Queue<Int64> _clickTimes = new Queue<Int64>();
        private Timer _timer;
        private Int32 _ticking;

        private Int32 _pending;
        private Double? _target;
        private Char _targetAxis = 'X';
        private Int64 _firstClickAt;
        private Double _pathLo;
        private Double _pathHi;
        private Double[] _startPos = Array.Empty<Double>();
        private Int64 _lastSendAt;
        private Double _lastCmdV;
        private Int64 _lastDropAt;
        private Double[] _lastMpos = Array.Empty<Double>();
        private Int64 _mposSince;
        private Int64 _waitSince;
        private Int64 _runStillSince;
        private Double? _zRunOffset;
        private Boolean _sessionFromIdle;
        private Char _axis = 'X';

        public JogEngine(MakeraLink link, JogConfig config = null, Action<String> log = null)
        {
            this._link = link;
            this.Config = config ?? new JogConfig();
            this._log = log ?? (_ => { });
        }

        /// <summary>Clicks were thrown away (machine busy, cap reached, link down).</summary>
        public event Action Dropped;
        /// <summary>A move was clamped at a soft limit.</summary>
        public event Action LimitHit;
        /// <summary>A move went out: axis, clicks, distance.</summary>
        public event Action<Char, Int32, Double> Sent;

        public JogConfig Config { get; set; }

        /// <summary>Optional detailed trace (tests / debugging).</summary>
        public Action<String> Trace { get; set; }

        public Double Step { get; set; } = 0.1;

        public Boolean Enabled { get; set; } = true;

        public Char Axis
        {
            get => this._axis;
            set
            {
                if (value != this._axis)
                {
                    Interlocked.Exchange(ref this._pending, 0);
                    this.EndSession();
                }
                this._axis = value;
            }
        }

        public Int64 LastSendAt => this._lastSendAt;

        public void Start()
        {
            this._timer ??= new Timer(_ => this.SafeTick(), null, this.Config.TickMs, this.Config.TickMs);
        }

        public void Stop()
        {
            this._timer?.Dispose();
            this._timer = null;
        }

        public void Dispose() => this.Stop();

        /// <summary>Signed number of detents on the current axis.</summary>
        public void Click(Int32 n)
        {
            if (!this.Enabled || n == 0)
            {
                return;
            }
            var t = MakeraLink.Now;
            if (this._target == null && this._firstClickAt == 0)
            {
                this._firstClickAt = t;
            }
            Interlocked.Add(ref this._pending, n);
            lock (this._clickLock)
            {
                for (var i = 0; i < Math.Min(Math.Abs(n), 100); i++)
                {
                    this._clickTimes.Enqueue(t);
                }
                while (this._clickTimes.Count > 400)
                {
                    this._clickTimes.Dequeue();
                }
            }
        }

        /// <summary>Drop whatever is pending.</summary>
        public void CancelPending() => Interlocked.Exchange(ref this._pending, 0);

        private void SafeTick()
        {
            if (Interlocked.Exchange(ref this._ticking, 1) == 1)
            {
                return;
            }
            try
            {
                this.Tick();
            }
            catch (Exception ex)
            {
                this._log($"jog tick: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref this._ticking, 0);
            }
        }

        private Double HandRate(Int64 now)
        {
            lock (this._clickLock)
            {
                while (this._clickTimes.Count > 0 && now - this._clickTimes.Peek() > this.Config.HandWindowMs)
                {
                    this._clickTimes.Dequeue();
                }
                if (this._clickTimes.Count == 0)
                {
                    return 0;
                }
                // At the start of a turn the window isn't full yet: dividing by the whole window would
                // make a brisk turn look slow, so the first moves crawl and the queue falls behind.
                var spanMs = Math.Clamp(now - this._clickTimes.Peek() + this.Config.TickMs, 100, this.Config.HandWindowMs);
                return this._clickTimes.Count / (spanMs / 1000.0);
            }
        }

        private void EndSession()
        {
            this._target = null;
            this._firstClickAt = 0;
            this._waitSince = 0;
        }

        private static Int32 AxisIndex(Char a) => "XYZA".IndexOf(a);

        private Boolean Settled(MachineStatus st) =>
            st.IsIdle || (st.Stationary && this._runStillSince != 0 && st.AtMs - this._runStillSince >= SettleMs);

        private Double[] Planned(MachineStatus st)
        {
            var off = this._zRunOffset;
            if (st.IsIdle || off == null || st.MPos.Length < 3)
            {
                return st.MPos;
            }
            var p = (Double[])st.MPos.Clone();
            p[2] -= off.Value;
            return p;
        }

        private void Drop(String why, Int32 n)
        {
            var now = MakeraLink.Now;
            if (now - this._lastDropAt > 150)
            {
                this._lastDropAt = now;
                this.Dropped?.Invoke();
            }
            this._log($"dropped {n} click(s): {why}");
        }

        internal void Tick()
        {
            var now = MakeraLink.Now;
            var st = this._link.Status;
            var connected = this._link.Conn == ConnState.Connected;
            var n = Volatile.Read(ref this._pending);

            if (st != null)
            {
                if (st.Stationary && !st.IsIdle)
                {
                    if (this._runStillSince == 0)
                    {
                        this._runStillSince = st.AtMs;
                    }
                }
                else
                {
                    this._runStillSince = 0;
                }
            }
            if (!connected)
            {
                this._zRunOffset = null;
            }

            if (!connected || st == null || st.IsAlarm || st.JobRunning || IsBusyState(st.State))
            {
                if (n != 0)
                {
                    Interlocked.Exchange(ref this._pending, 0);
                    this.Drop($"conn={this._link.Conn} state={st?.State} job={st?.JobRunning}", n);
                }
                this.EndSession();
                return;
            }

            var active = n != 0 || now - this._lastSendAt < 1000;
            this._link.SetPollIntervalMs(active ? 50 : 200);

            // During an X/Y/A jog that started Idle, Z doesn't move: a Z difference while moving is the
            // Z1's moving-vs-Idle reporting offset.
            if (this._target != null && this._targetAxis != 'Z' && this._sessionFromIdle && !st.IsIdle && st.MPos.Length > 2 && this._startPos.Length > 2)
            {
                this._zRunOffset = st.MPos[2] - this._startPos[2];
            }
            var plan = this.Planned(st);

            if (n == 0)
            {
                var t = this._target;
                if (t != null && this.Settled(st) && this._link.PendingLines == 0 && now - this._lastSendAt > 300)
                {
                    var ai0 = AxisIndex(this._targetAxis);
                    var p = ai0 >= 0 && ai0 < plan.Length ? plan[ai0] : (Double?)null;
                    if ((p != null && Math.Abs(p.Value - t.Value) <= this.Tolerance(this._targetAxis, st)) || now - this._lastSendAt > 2000)
                    {
                        this.EndSession();
                    }
                }
                if (this._target == null)
                {
                    this._firstClickAt = 0;
                }
                this._waitSince = 0;
                return;
            }

            var a = this._axis;
            var ai = AxisIndex(a);
            if (!this.Config.Limits.TryGetValue(a, out var lim) || ai < 0 || ai >= plan.Length)
            {
                return;
            }
            var pos = plan[ai];
            if (this._target == null || this._targetAxis != a)
            {
                // Start only standing still, with nothing of ours in flight, from a status that
                // arrived after the first click. Clicks that wait too long are dropped, not saved up.
                if (!this.Settled(st) || this._link.PendingLines > 0 || st.AtMs <= this._firstClickAt)
                {
                    if (this._waitSince == 0)
                    {
                        this._waitSince = now;
                        this.Trace?.Invoke($"WAIT state={st.State} settled={this.Settled(st)} plines={this._link.PendingLines} fresh={st.AtMs > this._firstClickAt}");
                    }
                    else if (now - this._waitSince > this.Config.StartWaitMs)
                    {
                        Interlocked.Exchange(ref this._pending, 0);
                        this._waitSince = 0;
                        if (this._target == null)
                        {
                            this._firstClickAt = 0;
                        }
                        this.Drop($"no jog start for {this.Config.StartWaitMs} ms (state {st.State})", n);
                    }
                    return;
                }
                this._waitSince = 0;
                this._target = pos;
                this._targetAxis = a;
                this._pathLo = pos;
                this._pathHi = pos;
                this._startPos = (Double[])plan.Clone();
                this._sessionFromIdle = st.IsIdle;
                this.Trace?.Invoke($"START {a} pos={Fmt(pos)} sinceFirstClick={now - this._firstClickAt} pend={n}");
            }
            else if (this.OffPath(plan, ai, pos, this.Tolerance(a, st)))
            {
                Interlocked.Exchange(ref this._pending, 0);
                this.EndSession();
                this.Drop($"machine left the jog path (axis {a} at {pos:0.000}): something else moved it", n);
                return;
            }
            if (this._link.PendingLines >= 2)
            {
                return;
            }

            var stp = this.Step;
            var vmax = lim.MaxRateMmMin / 60.0;
            var vHand = Math.Min(this.HandRate(now) * stp, vmax);
            if (!SameArray(st.MPos, this._lastMpos))
            {
                this._lastMpos = st.MPos;
                this._mposSince = st.AtMs;
            }
            var readAt = now - this._mposSince <= this.Config.PositionMaxAgeMs ? this._mposSince : st.AtMs;
            var statusAgeS = (now - readAt + (this._link.LatencyMs ?? 30) / 2.0) / 1000.0;
            var rawLead = Math.Abs(this._target.Value - pos);
            var lead = !st.Stationary ? Math.Max(0.0, rawLead - this._lastCmdV * statusAgeS) : rawLead;
            var vFloor = Math.Max(this.Config.MinFeedMmMin / 60.0, Math.Max(vHand * 0.3, Math.Min(stp / 0.3, vmax)));
            var vCmd = Math.Clamp(vHand + (lead - vHand * this.Config.BufferS) / this.Config.CorrectS, vFloor, vmax);
            // Floor of 15 clicks (at most 5 mm): a steady turn must not lose clicks while the machine
            // gets going (its first, slow move runs before the faster ones queued behind it).
            var floorMm = Math.Max(stp, Math.Min(15 * stp, 5.0));
            var cap = Math.Max(floorMm, vCmd * vCmd / (2 * this.Config.AccelMmS2) + vCmd * this.Config.TickMs / 1000.0 +
                vHand * (this.Config.BufferS + this.Config.StartDelayS) + stp);
            var allowed = cap - lead;

            var maxClicks = (Int32)Math.Floor(Math.Max(0.0, allowed) / stp + 1e-9);
            if (Math.Abs(n) > maxClicks)
            {
                var drop = Math.Abs(n) - maxClicks;
                Interlocked.Add(ref this._pending, -Math.Sign(n) * drop);
                this.Drop($"cap {cap:0.00} lead {lead:0.00}", drop);
            }
            if (allowed < stp * 0.999)
            {
                return;
            }

            var pend = Volatile.Read(ref this._pending);
            var clicks = Math.Min(Math.Abs(pend), (Int32)Math.Floor(allowed / stp + 1e-9));
            if (clicks <= 0)
            {
                return;
            }
            var dir = Math.Sign(pend);
            var dist = dir * clicks * stp;

            if (this.Config.SoftLimitClamp)
            {
                var t = this._target.Value + dist;
                var lo = lim.SoftMin ?? Double.NegativeInfinity;
                var hi = lim.SoftMax ?? Double.PositiveInfinity;
                var clamped = Math.Clamp(t, lo, hi);
                if (clamped != t)
                {
                    // Never let the clamp move the axis the other way (a position outside the
                    // limits, e.g. not homed): stop at the limit instead.
                    var c = clamped - this._target.Value;
                    dist = Math.Sign(c) == Math.Sign(dist) ? c : 0.0;
                    Interlocked.Exchange(ref this._pending, 0);
                    this.LimitHit?.Invoke();
                    if (Math.Abs(dist) < 1e-4)
                    {
                        return;
                    }
                    clicks = 0;
                }
            }

            var feed = Math.Clamp(vCmd * 60.0, this.Config.MinFeedMmMin, lim.MaxRateMmMin);
            this._lastCmdV = feed / 60.0;
            if (clicks > 0)
            {
                Interlocked.Add(ref this._pending, -dir * clicks);
            }
            var to = this._target.Value + dist;
            this.Trace?.Invoke($"SEND to={Fmt(to)} k={clicks} F={feed:0} pos={Fmt(pos)} rawLead={Fmt(rawLead)} lead={Fmt(lead)} vHand={vHand * 60:0} cap={Fmt(cap)} age={now - readAt} st={st.State}");
            this._link.SendLine(Gcode.JogTo(a, to, feed), quiet: true);
            this._target = to;
            this._pathLo = Math.Min(this._pathLo, to);
            this._pathHi = Math.Max(this._pathHi, to);
            this._lastSendAt = now;
            this.Sent?.Invoke(a, clicks, dist);
        }

        private static Boolean IsBusyState(String s) =>
            s.Equals("Hold", StringComparison.OrdinalIgnoreCase) || s.Equals("Home", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Pause", StringComparison.OrdinalIgnoreCase) || s.Equals("Tool", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Sleep", StringComparison.OrdinalIgnoreCase);

        private static Boolean SameArray(Double[] x, Double[] y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }
            if (x.Length != y.Length)
            {
                return false;
            }
            for (var i = 0; i < x.Length; i++)
            {
                if (x[i] != y[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// True when the reported position can't come from this session's moves: the jogged axis
        /// outside the commanded path, or another axis moved (Z is never checked as an "other" axis).
        /// </summary>
        private Boolean OffPath(Double[] mpos, Int32 ai, Double pos, Double tol)
        {
            if (pos < this._pathLo - tol || pos > this._pathHi + tol)
            {
                return true;
            }
            for (var i = 0; i < this._startPos.Length && i < mpos.Length; i++)
            {
                if (i != ai && i != 2 && Math.Abs(mpos[i] - this._startPos[i]) > PathTolerance)
                {
                    return true;
                }
            }
            return false;
        }

        private Double Tolerance(Char axis, MachineStatus st) =>
            axis == 'Z' && !st.IsIdle && this._zRunOffset == null ? ZSlack : PathTolerance;

        public static String Fmt(Double v) => v.ToString("0.000", CultureInfo.InvariantCulture);
    }
}
