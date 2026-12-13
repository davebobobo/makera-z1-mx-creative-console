// Everything the plugin's actions need, without any Logitech types (so it can be tested alone):
// finding and connecting to the machine, the selected axis and step, the handwheel's virtual
// detents, zero/hold/resume/halt/unlock, soft limits, and the click sounds.

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;

    public sealed class Z1Settings
    {
        /// <summary>Machine IP. Empty = find it by its broadcast.</summary>
        public String Host { get; set; } = "";
        /// <summary>The user typed the IP: never switch to another machine by itself.</summary>
        public Boolean HostManual { get; set; }
        public String MachineName { get; set; } = "";
        public Boolean Sound { get; set; } = false;
        public Int32 Volume { get; set; } = 60;
        /// <summary>Dial ticks that make one step (virtual detents). 1 = every tick is a step.</summary>
        public Int32 TicksPerStep { get; set; } = 1;
        /// <summary>At most one step per dial event, whatever speed-up the host applies.</summary>
        public Boolean Damp { get; set; } = true;
        public Boolean InvertDial { get; set; }
        public Char Axis { get; set; } = 'X';
        public Double Step { get; set; } = 0.1;
    }

    public sealed class Z1Controller : IDisposable
    {
        public static readonly Double[] Steps = { 0.005, 0.01, 0.1, 1.0, 5.0 };
        public static readonly Char[] Axes = { 'X', 'Y', 'Z', 'A' };

        private readonly Action<String> _log;
        private readonly Object _tickLock = new Object();
        private readonly Dictionary<String, Int64> _armed = new Dictionary<String, Int64>();
        private Int32 _tickAcc;
        private Int64 _lastTickAt;
        private Timer _limitsTimer;
        private Int32 _changePending;
        private Timer _changeTimer;
        private Int32 _flushing;
        private Int32 _saveDirty;
        private Int64 _saveAt;
        private Timer _maintainTimer;
        private Int64 _lostSince;

        public Z1Controller(Action<String> log = null, Action<Z1Settings> saveSettings = null)
        {
            this._log = log ?? (_ => { });
            this.SaveSettings = saveSettings ?? (_ => { });
            this.Link = new MakeraLink(this._log);
            this.Engine = new JogEngine(this.Link, new JogConfig(), this._log);
            this.Discovery = new Discovery(this._log);
            this.Sound = new ClickSound(this._log);

            this.Link.StatusReceived += _ => this.RaiseChanged();
            this.Link.ConnChanged += this.OnConnChanged;
            this.Link.MessageReceived += this.OnMessage;
            this.Discovery.Found += this.OnFound;
            this.Engine.Sent += (_, _, _) => this.Sound.Play(SoundKind.Click);
            this.Engine.Dropped += () => this.Sound.Play(SoundKind.Drop);
            this.Engine.LimitHit += () => this.Sound.Play(SoundKind.Limit);
        }

        /// <summary>State, position, axis or step changed (throttled to ~8 per second).</summary>
        public event Action Changed;

        public MakeraLink Link { get; }
        public JogEngine Engine { get; }
        public Discovery Discovery { get; }
        public ClickSound Sound { get; }
        public Z1Settings Settings { get; private set; } = new Z1Settings();
        public Action<Z1Settings> SaveSettings { get; set; }
        public SoftLimits Limits { get; private set; } = SoftLimits.Z1();
        public String LastMessage { get; private set; }

        public Char Axis => this.Engine.Axis;
        public Double Step => this.Engine.Step;
        public ConnState Conn => this.Link.Conn;
        public MachineStatus Status => this.Link.Status;

        public void Start(Z1Settings settings, String dataDir)
        {
            this.Settings = settings ?? new Z1Settings();
            this.Engine.Axis = Array.IndexOf(Axes, this.Settings.Axis) >= 0 ? this.Settings.Axis : 'X';
            this.Engine.Step = Array.IndexOf(Steps, this.Settings.Step) >= 0 ? this.Settings.Step : 0.1;
            this.Sound.Enabled = this.Settings.Sound;
            this.Sound.Volume = this.Settings.Volume / 100f;
            if (dataDir != null)
            {
                this.Sound.Init(dataDir);
            }
            this.Engine.Start();
            if (!String.IsNullOrWhiteSpace(this.Settings.Host))
            {
                this.Link.Connect(this.Settings.Host.Trim());
            }
            else
            {
                this.Discovery.Start();
            }
            this._changeTimer = new Timer(_ => this.OnChangeTimer(), null, 100, 100);
            this._maintainTimer = new Timer(_ => this.Maintain(), null, 2000, 2000);
        }

        /// <summary>
        /// Listen for the machine's broadcast only while it's needed (no address yet, or ours has been
        /// unreachable for a while), so the UDP port is free for Makera Studio the rest of the time.
        /// </summary>
        private void Maintain()
        {
            try
            {
                var up = this.Link.Conn == ConnState.Connected || this.Link.Conn == ConnState.Stalled;
                if (up)
                {
                    if (this.Discovery.IsRunning)
                    {
                        this.Discovery.Stop();
                    }
                    return;
                }
                var noHost = this.Link.Host == null;
                var lostLong = this._lostSince != 0 && MakeraLink.Now - this._lostSince > 5000;
                if (!this.Settings.HostManual && (noHost || lostLong) && !this.Discovery.IsRunning)
                {
                    this.Discovery.Start();
                }
                this.RaiseChanged();
            }
            catch (Exception ex)
            {
                this._log($"maintain: {ex.Message}");
            }
        }

        public void Dispose()
        {
            this.SaveIfDirty(now: true);
            this._changeTimer?.Dispose();
            this._maintainTimer?.Dispose();
            this._limitsTimer?.Dispose();
            this.Engine.Dispose();
            this.Discovery.Dispose();
            this.Link.Dispose();
            this.Sound.Dispose();
        }

        // ---------------------------------------------------------------- connection

        /// <summary>Connect to [host] (typed by the user), or with an empty host go back to finding the machine.</summary>
        public void Reconnect(String host)
        {
            host = (host ?? "").Trim();
            this.Settings.Host = host;
            this.Settings.HostManual = host.Length > 0;
            this.Persist();
            if (host.Length > 0)
            {
                this.Discovery.Stop();
                this.Link.Connect(host);
            }
            else
            {
                this.Link.Disconnect();
                this._log("looking for a Makera machine on the network");
                this.Discovery.Start();
            }
            this.RaiseChanged();
        }

        private void OnFound(DiscoveredMachine m)
        {
            var s = this.Settings;
            var linkHost = this.Link.Host;
            var up = this.Link.Conn == ConnState.Connected || this.Link.Conn == ConnState.Stalled;
            if (linkHost == m.Ip)
            {
                return;   // already connected or trying to connect to it
            }
            if (s.HostManual)
            {
                return;
            }
            // Same machine, new address (DHCP), or nothing chosen yet: take it. Another machine only
            // when ours has been unreachable for a while and no name is saved.
            var sameName = s.MachineName.Length > 0 && s.MachineName == m.Name;
            var noneYet = s.Host.Length == 0 || this.Link.Host == null;
            var oursLost = !up && this._lostSince != 0 && MakeraLink.Now - this._lostSince > 8000;
            if (noneYet || (sameName && !up) || (oursLost && s.MachineName.Length == 0))
            {
                this._log($"found {m.Name} at {m.Ip}:{m.Port}");
                s.Host = m.Ip;
                s.MachineName = m.Name;
                this.Persist();
                this.Link.Connect(m.Ip, m.Port);
            }
        }

        private void OnConnChanged(ConnState c)
        {
            if (c == ConnState.Connected)
            {
                this._lostSince = 0;
                this.ScheduleSoftLimits();
            }
            else if (c == ConnState.Lost && this._lostSince == 0)
            {
                this._lostSince = MakeraLink.Now;
            }
            this.RaiseChanged();
        }

        // ---------------------------------------------------------------- soft limits (M211)

        private readonly StringBuilder _m211 = new StringBuilder();
        private Boolean _m211Collecting;

        private void ScheduleSoftLimits()
        {
            this._limitsTimer?.Dispose();
            var tries = 0;
            this._limitsTimer = new Timer(_ =>
            {
                try
                {
                    this.LimitsTick(ref tries);
                }
                catch (Exception ex)
                {
                    this._log($"soft limits: {ex.Message}");
                }
            }, null, 300, 1000);
        }

        private void LimitsTick(ref Int32 tries)
        {
            {
                tries++;
                var st = this.Link.Status;
                if (this.Link.Conn != ConnState.Connected || tries > 60)
                {
                    this._limitsTimer?.Dispose();
                    return;
                }
                if (st == null || !st.IsIdle || st.JobRunning || this._m211Collecting)
                {
                    return;
                }
                this._limitsTimer?.Dispose();
                lock (this._m211)
                {
                    this._m211.Clear();
                    this._m211Collecting = true;
                }
                this.Link.SendLine("M211", onAck: (ok, _) => this.FinishSoftLimits());
            }
        }

        private void OnMessage(String line)
        {
            this.LastMessage = line;
            lock (this._m211)
            {
                if (this._m211Collecting && (this._m211.Length > 0 || SoftLimits.IsHead(line)) &&
                    !line.StartsWith("ok", StringComparison.OrdinalIgnoreCase))
                {
                    this._m211.Append(line).Append(',');
                }
            }
            if (line.StartsWith("error", StringComparison.OrdinalIgnoreCase) || line.IndexOf("alarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("halt", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                this._log($"<- {line}");
            }
        }

        private void FinishSoftLimits()
        {
            String text;
            lock (this._m211)
            {
                this._m211Collecting = false;
                text = this._m211.ToString();
            }
            var got = SoftLimits.Parse(text);
            if (got != null)
            {
                this.Limits = got;
            }
            this.Engine.Config.ApplySoftLimits(this.Limits);
            this._log($"soft limits: {this.Limits}");
        }

        // ---------------------------------------------------------------- jogging

        public void SelectAxis(Char axis)
        {
            if (Array.IndexOf(Axes, axis) < 0 || this.Engine.Axis == axis)
            {
                return;
            }
            lock (this._tickLock)
            {
                this._tickAcc = 0;
            }
            this.Engine.Axis = axis;
            this.Settings.Axis = axis;
            this.Persist();
            this.RaiseChanged();
        }

        public void SetStep(Double step)
        {
            if (this.Engine.Step == step)
            {
                return;
            }
            this.Engine.CancelPending();
            this.Engine.Step = step;
            this.Settings.Step = step;
            this.Persist();
            this.RaiseChanged();
        }

        public void CycleStep(Int32 dir)
        {
            var i = Array.IndexOf(Steps, this.Engine.Step);
            if (i < 0)
            {
                i = 2;
            }
            this.SetStep(Steps[Math.Clamp(i + Math.Sign(dir), 0, Steps.Length - 1)]);
        }

        /// <summary>
        /// Raw dial ticks. With TicksPerStep &gt; 1 several ticks make one step (virtual detents).
        /// With Damp on, one dial event moves at most one step, whatever speed-up the host applies.
        /// </summary>
        public void DialTicks(Int32 diff, Char? axis = null)
        {
            if (diff == 0)
            {
                return;
            }
            if (axis.HasValue)
            {
                this.SelectAxis(axis.Value);
            }
            if (this.Settings.InvertDial)
            {
                diff = -diff;
            }
            Int32 clicks;
            lock (this._tickLock)
            {
                var now = MakeraLink.Now;
                // A pause or a change of direction starts the detent count over.
                if (now - this._lastTickAt > 600 || Math.Sign(this._tickAcc) == -Math.Sign(diff))
                {
                    this._tickAcc = 0;
                }
                this._lastTickAt = now;
                var per = Math.Max(1, this.Settings.TicksPerStep);
                if (this.Settings.Damp)
                {
                    diff = Math.Sign(diff) * Math.Min(Math.Abs(diff), per);
                }
                this._tickAcc += diff;
                clicks = this._tickAcc / per;
                this._tickAcc -= clicks * per;
            }
            if (clicks != 0)
            {
                this.Engine.Click(clicks);
            }
        }

        // ---------------------------------------------------------------- machine commands

        /// <summary>
        /// Commands that change something (zero) must be pressed twice within 2 s.
        /// Returns true when this press is the confirming one.
        /// </summary>
        public Boolean Confirm(String key)
        {
            var now = MakeraLink.Now;
            lock (this._armed)
            {
                if (this._armed.TryGetValue(key, out var at) && now - at < 2000)
                {
                    this._armed.Remove(key);
                    return true;
                }
                this._armed[key] = now;
            }
            this.RaiseChanged();
            return false;
        }

        public Boolean IsArmed(String key)
        {
            lock (this._armed)
            {
                return this._armed.TryGetValue(key, out var at) && MakeraLink.Now - at < 2000;
            }
        }

        public Boolean CanCommand(out String why)
        {
            var st = this.Link.Status;
            if (this.Link.Conn != ConnState.Connected || st == null)
            {
                why = "not connected";
                return false;
            }
            if (st.JobRunning)
            {
                why = "job running";
                return false;
            }
            why = null;
            return true;
        }

        public void Zero(String axes)
        {
            if (!this.CanCommand(out var why))
            {
                this._log($"zero {axes}: {why}");
                this.Sound.Play(SoundKind.Drop);
                return;
            }
            this.Link.SendLine(Gcode.ZeroAxes(axes));
        }

        /// <summary>Z all the way up (G53 G0 Z-2: just under the homed position, which is the soft max).</summary>
        public void ZUp()
        {
            if (!this.CanCommand(out var why) || !this.Link.Status.Stationary)
            {
                this._log($"Z up: {why ?? "machine moving"}");
                this.Sound.Play(SoundKind.Drop);
                return;
            }
            this.Engine.CancelPending();
            this.Link.SendLine("G53G0Z-2");
        }

        /// <summary>Homing cycle ($H): the machine finds its reference switches and ends at its home position.</summary>
        public void Home()
        {
            if (!this.CanCommand(out var why) || !this.Link.Status.Stationary)
            {
                this._log($"home: {why ?? "machine moving"}");
                this.Sound.Play(SoundKind.Drop);
                return;
            }
            this.Engine.CancelPending();
            this.Link.SendLine("$H");
        }

        /// <summary>Z all the way up first, then X/Y to the work zero (Z stays up).</summary>
        public void GoToWorkZero()
        {
            if (!this.CanCommand(out var why) || !this.Link.Status.Stationary)
            {
                this._log($"go to zero: {why ?? "machine moving"}");
                this.Sound.Play(SoundKind.Drop);
                return;
            }
            this.Engine.CancelPending();
            this.Link.SendLine("G53G0Z-2");
            this.Link.SendLine("G90G0X0Y0");
        }

        public void FeedHold() => this.Link.FeedHold();

        public void Resume() => this.Link.Resume();

        public void Halt()
        {
            this.Engine.CancelPending();
            this.Link.Halt();
        }

        public void Unlock() => this.Link.SendLine("$X");

        public void ApplyOptions(Boolean sound, Int32 volume, Int32 ticksPerStep, Boolean damp, Boolean invert)
        {
            var s = this.Settings;
            s.Sound = sound;
            s.Volume = Math.Clamp(volume, 0, 100);
            s.TicksPerStep = Math.Clamp(ticksPerStep, 1, 20);
            s.Damp = damp;
            s.InvertDial = invert;
            this.Sound.Enabled = sound;
            this.Sound.Volume = s.Volume / 100f;
            this.Persist();
        }

        // ---------------------------------------------------------------- display helpers

        /// <summary>
        /// Marks the display as out of date. Never calls the handlers on the caller's thread: a key
        /// press (or the network reader) returns at once, and one timer thread redraws the keys.
        /// </summary>
        public void RaiseChanged() => Interlocked.Exchange(ref this._changePending, 1);

        private void OnChangeTimer()
        {
            // One flush at a time: timer callbacks can overlap if a redraw is slow.
            if (Interlocked.Exchange(ref this._flushing, 1) == 1)
            {
                return;
            }
            try
            {
                this.SaveIfDirty();
                if (Interlocked.Exchange(ref this._changePending, 0) == 0)
                {
                    return;
                }
                var handlers = this.Changed;
                if (handlers == null)
                {
                    return;
                }
                // Each handler on its own: one that throws must not stop the others from redrawing.
                foreach (var d in handlers.GetInvocationList())
                {
                    try
                    {
                        ((Action)d).Invoke();
                    }
                    catch (Exception ex)
                    {
                        this._log($"changed handler {d.Method.DeclaringType?.Name}.{d.Method.Name}: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                this._log($"change timer: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref this._flushing, 0);
            }
        }

        private void Persist()
        {
            Interlocked.Exchange(ref this._saveDirty, 1);
            Interlocked.Exchange(ref this._saveAt, MakeraLink.Now);
        }

        /// <summary>Writes the settings off the caller's thread, half a second after the last change.</summary>
        private void SaveIfDirty(Boolean now = false)
        {
            if (Volatile.Read(ref this._saveDirty) == 0 || (!now && MakeraLink.Now - Interlocked.Read(ref this._saveAt) < 500))
            {
                return;
            }
            Interlocked.Exchange(ref this._saveDirty, 0);
            try
            {
                this.SaveSettings(this.Settings);
            }
            catch (Exception ex)
            {
                this._log($"save settings: {ex.Message}");
            }
        }

        /// <summary>Work position of [axis] for display, or null.</summary>
        public Double? WorkPos(Char axis)
        {
            var st = this.Link.Status;
            var i = Array.IndexOf(Axes, axis);
            return st != null && i >= 0 && i < st.WPos.Length ? st.WPos[i] : (Double?)null;
        }

        public String StateText()
        {
            switch (this.Link.Conn)
            {
                case ConnState.Connected:
                    var st = this.Link.Status;
                    if (st == null)
                    {
                        return "?";
                    }
                    if (st.JobRunning)
                    {
                        return "Job";
                    }
                    return st.State switch
                    {
                        "Idle" => "Ready",
                        "Run" => "Running",
                        "Hold" => "Hold",
                        "Alarm" => "Alarm",
                        "Home" => "Homing",
                        "Pause" => "Paused",
                        "Tool" => "Tool change",
                        _ => st.State,
                    };
                case ConnState.Stalled:
                    return "No reply";
                case ConnState.Connecting:
                    return "Connecting…";
                case ConnState.Lost:
                    return "Offline";
                default:
                    return this.Discovery.IsRunning ? "Searching…" : "Offline";
            }
        }

        public static String FormatStep(Double step) => step.ToString(step < 0.01 ? "0.000" : step < 0.1 ? "0.00" : step < 1 ? "0.0" : "0", CultureInfo.InvariantCulture);

        public static String FormatPos(Double? v, Char axis)
        {
            if (!v.HasValue)
            {
                return "–";
            }
            var s = v.Value.ToString(axis == 'A' ? "0.00" : "0.000", CultureInfo.InvariantCulture);
            return s.StartsWith("-") ? "−" + s.Substring(1) : s;
        }
    }
}
