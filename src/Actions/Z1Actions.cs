namespace Loupedeck.Z1JogPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Globalization;

    using Loupedeck.Z1JogPlugin.Core;

    internal static class Z1Groups
    {
        public const String Root = "Makera Z1";
        public const String Axes = "Makera Z1###Select axis";
        public const String Steps = "Makera Z1###Step size";
        public const String Zero = "Makera Z1###Set work zero";
        public const String Machine = "Makera Z1###Machine";
    }

    // ------------------------------------------------------------------------------------ dial

    /// <summary>
    /// The handwheel: each step of the dial jogs the selected axis (or a fixed one) by the selected
    /// step size. Put it on the Dialpad's big dial.
    /// </summary>
    public class HandwheelAdjustment : PluginDynamicAdjustment
    {
        private Int32 _logged;
        private String _lastValue;

        public HandwheelAdjustment()
            : base(hasReset: false)
        {
            this.AddParameter("sel", "Jog wheel (selected axis)", Z1Groups.Root);
            foreach (var a in Z1Controller.Axes)
            {
                this.AddParameter(a.ToString(), $"Jog wheel {a}", Z1Groups.Root);
            }
        }

        private Z1Controller M => (this.Plugin as Z1JogPlugin)?.Machine;

        protected override Boolean OnLoad()
        {
            if (this.M != null)
            {
                this.M.Changed += this.OnChanged;
            }
            return true;
        }

        protected override Boolean OnUnload()
        {
            if (this.M != null)
            {
                this.M.Changed -= this.OnChanged;
            }
            return true;
        }

        private void OnChanged()
        {
            var v = this.GetAdjustmentValue("sel") + this.M?.Axis + this.M?.Step;
            if (v == this._lastValue)
            {
                return;
            }
            this._lastValue = v;
            try
            {
                this.AdjustmentValueChanged();
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"handwheel redraw: {ex.GetType().Name}: {ex.Message}");
            }
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            var m = this.M;
            if (m == null)
            {
                return;
            }
            // Log only the first events: a log line per dial event floods the plugin log.
            if (this._logged < 20)
            {
                this._logged++;
                PluginLog.Info($"dial diff={diff}");
            }
            Char? axis = actionParameter != null && actionParameter.Length == 1 ? actionParameter[0] : (Char?)null;
            m.DialTicks(diff, axis);
        }

        protected override String GetAdjustmentValue(String actionParameter)
        {
            var m = this.M;
            if (m == null)
            {
                return "";
            }
            var axis = actionParameter != null && actionParameter.Length == 1 ? actionParameter[0] : m.Axis;
            return $"{axis} {Z1Controller.FormatPos(m.WorkPos(axis), axis)}";
        }

        protected override BitmapImage GetAdjustmentImage(String actionParameter, PluginImageSize imageSize)
        {
            var m = this.M;
            var axis = actionParameter != null && actionParameter.Length == 1 ? actionParameter[0] : (m?.Axis ?? 'X');
            var (w, h) = Px.Of(imageSize);
            return KeyArt.Dial(w, h, axis, m == null ? "" : Z1Controller.FormatStep(m.Step));
        }
    }

    /// <summary>Changes the step size by turning (e.g. the Dialpad's roller).</summary>
    public class StepAdjustment : PluginDynamicAdjustment
    {
        private Int64 _lastAt;
        private Int32 _acc;

        public StepAdjustment()
            : base("Step size (turn)", "Change the step size with the roller or a dial", Z1Groups.Root, hasReset: false)
        {
        }

        private Z1Controller M => (this.Plugin as Z1JogPlugin)?.Machine;

        private Double _shownStep = -1;

        protected override Boolean OnLoad()
        {
            if (this.M != null)
            {
                this.M.Changed += this.OnChanged;
            }
            return true;
        }

        protected override Boolean OnUnload()
        {
            if (this.M != null)
            {
                this.M.Changed -= this.OnChanged;
            }
            return true;
        }

        private void OnChanged()
        {
            var step = this.M?.Step ?? -1;
            if (step == this._shownStep)
            {
                return;
            }
            this._shownStep = step;
            try
            {
                this.AdjustmentValueChanged();
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"step dial redraw: {ex.GetType().Name}: {ex.Message}");
            }
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            var m = this.M;
            if (m == null || diff == 0)
            {
                return;
            }
            // Two ticks per change and at most one change per 150 ms, so a roller flick doesn't race
            // from 0.005 to 5 mm.
            var now = Environment.TickCount64;
            if (Math.Sign(this._acc) == -Math.Sign(diff) || now - this._lastAt > 800)
            {
                this._acc = 0;
            }
            this._acc += diff;
            if (Math.Abs(this._acc) >= 2 && now - this._lastAt > 150)
            {
                m.CycleStep(this._acc);
                this._acc = 0;
                this._lastAt = now;
            }
        }

        protected override String GetAdjustmentValue(String actionParameter) =>
            this.M == null ? "" : $"{Z1Controller.FormatStep(this.M.Step)} mm";

        protected override BitmapImage GetAdjustmentImage(String actionParameter, PluginImageSize imageSize)
        {
            var (w, h) = Px.Of(imageSize);
            return KeyArt.StepDial(w, h, this.M == null ? "" : Z1Controller.FormatStep(this.M.Step));
        }
    }

    // ------------------------------------------------------------------------------------ keys

    /// <summary>Base for keys that redraw when the machine's state changes.</summary>
    public abstract class Z1Command : PluginDynamicCommand
    {
        private readonly ConcurrentDictionary<String, String> _shown = new ConcurrentDictionary<String, String>();

        protected Z1Command()
            : base()
        {
        }

        private Z1Controller _subscribed;

        protected Z1Controller M
        {
            get
            {
                var m = (this.Plugin as Z1JogPlugin)?.Machine;
                if (m != null && !ReferenceEquals(m, this._subscribed))
                {
                    if (this._subscribed != null)
                    {
                        this._subscribed.Changed -= this.OnChanged;
                    }
                    this._subscribed = m;
                    m.Changed += this.OnChanged;
                }
                return m;
            }
        }

        protected override Boolean OnLoad()
        {
            _ = this.M;
            return true;
        }

        protected override Boolean OnUnload()
        {
            if (this._subscribed != null)
            {
                this._subscribed.Changed -= this.OnChanged;
                this._subscribed = null;
            }
            return true;
        }

        /// <summary>What a key shows, as text: the key is redrawn only when this changes.</summary>
        protected abstract String Signature(String actionParameter);

        protected abstract String[] ParameterNames { get; }

        private void OnChanged()
        {
            foreach (var p in this.ParameterNames)
            {
                try
                {
                    var sig = this.Signature(p);
                    if (!this._shown.TryGetValue(p, out var old) || old != sig)
                    {
                        this._shown[p] = sig;
                        this.ActionImageChanged(p);
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Warning($"{this.GetType().Name} redraw {p}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>Every key press is logged, so the log shows whether presses arrive.</summary>
        protected override void RunCommand(String actionParameter)
        {
            PluginLog.Info($"key {this.GetType().Name} {actionParameter}");
            try
            {
                this.Run(actionParameter);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"key {this.GetType().Name} {actionParameter}");
            }
        }

        protected abstract void Run(String actionParameter);
    }

    /// <summary>Selects the axis the handwheel moves; shows the axis' work position.</summary>
    public class AxisCommand : Z1Command
    {
        public AxisCommand()
        {
            foreach (var a in Z1Controller.Axes)
            {
                this.AddParameter(a.ToString(), $"Axis {a}", Z1Groups.Axes);
            }
        }

        protected override String[] ParameterNames => new[] { "X", "Y", "Z", "A" };

        protected override void Run(String actionParameter)
        {
            if (actionParameter?.Length == 1)
            {
                this.M?.SelectAxis(actionParameter[0]);
            }
        }

        protected override String Signature(String p)
        {
            var m = this.M;
            if (m == null || p?.Length != 1)
            {
                return "";
            }
            return $"{m.Axis == p[0]}|{Z1Controller.FormatPos(m.WorkPos(p[0]), p[0])}";
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var m = this.M;
            if (actionParameter?.Length != 1)
            {
                return null;
            }
            var a = actionParameter[0];
            var (w, h) = Px.Of(imageSize);
            return KeyArt.Axis(w, h, a, m == null ? "–" : Z1Controller.FormatPos(m.WorkPos(a), a), m != null && m.Axis == a);
        }
    }

    /// <summary>Selects the step size (mm per dial step), or steps through them.</summary>
    public class StepCommand : Z1Command
    {
        public StepCommand()
        {
            foreach (var s in Z1Controller.Steps)
            {
                var name = s.ToString(CultureInfo.InvariantCulture);
                this.AddParameter(name, $"Step {Z1Controller.FormatStep(s)} mm", Z1Groups.Steps);
            }
            this.AddParameter("next", "Next step size", Z1Groups.Steps);
            this.AddParameter("prev", "Previous step size", Z1Groups.Steps);
        }

        protected override String[] ParameterNames => new[] { "0.005", "0.01", "0.1", "1", "5", "next", "prev" };

        protected override void Run(String actionParameter)
        {
            var m = this.M;
            if (m == null)
            {
                return;
            }
            if (actionParameter == "next")
            {
                m.CycleStep(+1);
            }
            else if (actionParameter == "prev")
            {
                m.CycleStep(-1);
            }
            else if (Double.TryParse(actionParameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
            {
                m.SetStep(s);
            }
        }

        protected override String Signature(String p) => this.M == null ? "" : Z1Controller.FormatStep(this.M.Step);

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var m = this.M;
            if (m == null)
            {
                return null;
            }
            var (w, h) = Px.Of(imageSize);
            if (actionParameter == "next" || actionParameter == "prev")
            {
                return KeyArt.StepCycle(w, h, Z1Controller.FormatStep(m.Step), actionParameter == "next");
            }
            if (!Double.TryParse(actionParameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
            {
                return null;
            }
            return KeyArt.Step(w, h, Z1Controller.FormatStep(s), m.Step == s);
        }
    }

    /// <summary>Sets the work zero of one or more axes. Press twice within 2 seconds.</summary>
    public class ZeroCommand : Z1Command
    {
        private static readonly String[] Names = { "X", "Y", "Z", "XY", "XYZ" };

        public ZeroCommand()
        {
            foreach (var n in Names)
            {
                this.AddParameter(n, $"Zero {n} (press twice)", Z1Groups.Zero);
            }
        }

        protected override String[] ParameterNames => Names;

        protected override void Run(String actionParameter)
        {
            var m = this.M;
            if (m == null || String.IsNullOrEmpty(actionParameter))
            {
                return;
            }
            if (m.Confirm("zero" + actionParameter))
            {
                m.Zero(actionParameter);
            }
            this.ActionImageChanged(actionParameter);
            // Redraw again when the 2 s window has run out.
            System.Threading.Tasks.Task.Delay(2100).ContinueWith(_ => this.ActionImageChanged(actionParameter));
        }

        protected override String Signature(String p) => this.M == null ? "" : $"{this.M.IsArmed("zero" + p)}";

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var m = this.M;
            if (m == null || String.IsNullOrEmpty(actionParameter))
            {
                return null;
            }
            var (w, h) = Px.Of(imageSize);
            return KeyArt.Zero(w, h, actionParameter, m.IsArmed("zero" + actionParameter));
        }
    }

    /// <summary>Hold, resume, stop, unlock, Z up.</summary>
    public class MachineCommand : Z1Command
    {
        public MachineCommand()
        {
            this.AddParameter("hold", "Hold (feed hold)", Z1Groups.Machine);
            this.AddParameter("resume", "Resume", Z1Groups.Machine);
            this.AddParameter("stop", "Stop (immediately, then unlock)", Z1Groups.Machine);
            this.AddParameter("unlock", "Unlock / clear alarm ($X)", Z1Groups.Machine);
            this.AddParameter("zup", "Z all the way up", Z1Groups.Machine);
            this.AddParameter("home", "Home ($H, press twice)", Z1Groups.Machine);
            this.AddParameter("gozero", "Go to XY zero, Z up (press twice)", Z1Groups.Machine);
        }

        protected override String[] ParameterNames => new[] { "hold", "resume", "stop", "unlock", "zup", "home", "gozero" };

        protected override void Run(String actionParameter)
        {
            var m = this.M;
            if (m == null)
            {
                return;
            }
            switch (actionParameter)
            {
                case "hold": m.FeedHold(); break;
                case "resume": m.Resume(); break;
                case "stop": m.Halt(); break;
                case "unlock": m.Unlock(); break;
                case "zup": m.ZUp(); break;
                case "home":
                case "gozero":
                    if (m.Confirm(actionParameter))
                    {
                        if (actionParameter == "home")
                        {
                            m.Home();
                        }
                        else
                        {
                            m.GoToWorkZero();
                        }
                    }
                    this.ActionImageChanged(actionParameter);
                    var param = actionParameter;
                    System.Threading.Tasks.Task.Delay(2100).ContinueWith(_ => this.ActionImageChanged(param));
                    break;
            }
        }

        protected override String Signature(String p) => $"{Tones.Of(this.M)}|{this.M?.IsArmed(p)}";

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            if (String.IsNullOrEmpty(actionParameter))
            {
                return null;
            }
            var m = this.M;
            var (w, h) = Px.Of(imageSize);
            var armed = m != null && (actionParameter == "home" || actionParameter == "gozero") && m.IsArmed(actionParameter);
            return KeyArt.Machine(w, h, actionParameter, Tones.Of(m), armed);
        }
    }

    /// <summary>Connection and machine state. Press: reconnect (finds the machine again if needed).</summary>
    public class StatusCommand : Z1Command
    {
        public StatusCommand()
        {
            this.AddParameter("status", "Z1 status (press = reconnect)", Z1Groups.Root);
        }

        protected override String[] ParameterNames => new[] { "status" };

        protected override void Run(String actionParameter)
        {
            var m = this.M;
            if (m == null)
            {
                return;
            }
            if (m.Conn != ConnState.Connected)
            {
                m.Reconnect(m.Settings.HostManual ? m.Settings.Host : "");
            }
        }

        protected override String Signature(String p) => Tones.Of(this.M).ToString();

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var (w, h) = Px.Of(imageSize);
            return KeyArt.Status(w, h, Tones.Of(this.M));
        }
    }

    /// <summary>Machine state as the keys show it.</summary>
    internal static class Tones
    {
        public static MachineTone Of(Z1Controller m)
        {
            if (m == null)
            {
                return MachineTone.Offline;
            }
            switch (m.Conn)
            {
                case ConnState.Connected:
                    var st = m.Status;
                    if (st == null)
                    {
                        return MachineTone.Connecting;
                    }
                    if (st.IsAlarm)
                    {
                        return MachineTone.Alarm;
                    }
                    if (st.JobRunning || st.State == "Run" || st.State == "Home")
                    {
                        return MachineTone.Running;
                    }
                    if (st.State == "Hold" || st.State == "Pause" || st.State == "Tool")
                    {
                        return MachineTone.Hold;
                    }
                    return MachineTone.Ready;
                case ConnState.Stalled:
                    return MachineTone.NoReply;
                case ConnState.Connecting:
                    return MachineTone.Connecting;
                case ConnState.Lost:
                    return MachineTone.Offline;
                default:
                    return m.Discovery.IsRunning ? MachineTone.Searching : MachineTone.Offline;
            }
        }
    }

    /// <summary>Pixel size of a key image.</summary>
    internal static class Px
    {
        private static readonly ConcurrentDictionary<PluginImageSize, (Int32, Int32)> Sizes = new ConcurrentDictionary<PluginImageSize, (Int32, Int32)>();

        public static (Int32 W, Int32 H) Of(PluginImageSize size) => Sizes.GetOrAdd(size, s =>
        {
            using (var b = new BitmapBuilder(s))
            {
                return (b.Width, b.Height);
            }
        });
    }

    /// <summary>
    /// Settings, edited when the action is put on a key: machine IP (empty = find it), click sound,
    /// volume, dial ticks per step, damping, direction. Press the key to apply them.
    /// </summary>
    public class SettingsCommand : ActionEditorCommand
    {
        private const String HostCtl = "host";
        private const String SoundCtl = "sound";
        private const String VolumeCtl = "volume";
        private const String TicksCtl = "ticks";
        private const String DampCtl = "damp";
        private const String InvertCtl = "invert";

        public SettingsCommand()
            : base(DeviceType.All)
        {
            this.Name = "Z1Settings";
            this.DisplayName = "Z1 settings (press = apply)";
            this.GroupName = Z1Groups.Root;
            this.Description = "Connection and jog wheel settings. After changing them, press the key once.";

            this.ActionEditor.AddControlEx(new ActionEditorTextbox(HostCtl, "Z1 IP address", "Leave empty to find the machine on the network automatically")
                .SetPlaceholder("automatic"));
            this.ActionEditor.AddControlEx(new ActionEditorCheckbox(SoundCtl, "Click sound", "A click per step, a thud when clicks are dropped, a double beep at a soft limit")
                .SetDefaultValue(false));
            this.ActionEditor.AddControlEx(new ActionEditorSlider(VolumeCtl, "Volume", "Volume of the click sound")
                .SetValues(0, 100, 60, 5)
                .SetFormatString("{0} %"));
            this.ActionEditor.AddControlEx(new ActionEditorSlider(TicksCtl, "Dial ticks per step", "More ticks = turn the dial further for each step")
                .SetValues(1, 10, 1, 1));
            this.ActionEditor.AddControlEx(new ActionEditorCheckbox(DampCtl, "Damp acceleration", "At most one step per dial event, however fast the dial turns")
                .SetDefaultValue(true));
            this.ActionEditor.AddControlEx(new ActionEditorCheckbox(InvertCtl, "Reverse dial direction", "")
                .SetDefaultValue(false));
        }

        private Z1Controller M => (this.Plugin as Z1JogPlugin)?.Machine;

        private String _shown;

        protected override Boolean OnLoad()
        {
            if (this.M != null)
            {
                this.M.Changed += this.OnChanged;
            }
            return true;
        }

        protected override Boolean OnUnload()
        {
            if (this.M != null)
            {
                this.M.Changed -= this.OnChanged;
            }
            return true;
        }

        private void OnChanged()
        {
            var text = Tones.Of(this.M).ToString();
            if (text == this._shown)
            {
                return;
            }
            this._shown = text;
            try
            {
                this.ActionImageChanged();
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"settings key redraw: {ex.GetType().Name}: {ex.Message}");
            }
        }

        protected override Boolean RunCommand(ActionEditorActionParameters p)
        {
            PluginLog.Info("key Z1Settings");
            var m = this.M;
            if (m == null)
            {
                return false;
            }
            var host = p.GetString(HostCtl, "")?.Trim() ?? "";
            var sound = p.GetBoolean(SoundCtl, false);
            var volume = ReadInt(p, VolumeCtl, 60);
            var ticks = ReadInt(p, TicksCtl, 1);
            var damp = p.GetBoolean(DampCtl, true);
            var invert = p.GetBoolean(InvertCtl, false);
            m.ApplyOptions(sound, volume, ticks, damp, invert);
            PluginLog.Info($"settings applied: host='{host}' sound={sound} volume={volume} ticks={ticks} damp={damp} invert={invert}");
            var hostChanged = host != (m.Settings.HostManual ? m.Settings.Host : "");
            if (hostChanged || m.Conn != ConnState.Connected)
            {
                m.Reconnect(host);
            }
            if (sound)
            {
                m.Sound.Play(SoundKind.Click);
            }
            return true;
        }

        private static Int32 ReadInt(ActionEditorActionParameters p, String name, Int32 def)
        {
            var s = p.GetString(name, null);
            return s != null && Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (Int32)Math.Round(d) : def;
        }

        protected override BitmapImage GetCommandImage(ActionEditorActionParameters actionParameters, Int32 imageWidth, Int32 imageHeight) =>
            KeyArt.Settings(imageWidth, imageHeight, Tones.Of(this.M));
    }
}
