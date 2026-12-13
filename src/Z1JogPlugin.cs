namespace Loupedeck.Z1JogPlugin
{
    using System;
    using System.Globalization;

    using Loupedeck.Z1JogPlugin.Core;

    // Plugin-level logic: one connection to the Makera Z1 shared by all actions.
    // A universal plugin: it works whatever application is in the foreground.

    public class Z1JogPlugin : Plugin
    {
        private Int64 _searchSince;
        private String _lastStatusText;
        private System.Threading.Timer _statusTimer;

        public Z1JogPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);
        }

        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        internal Z1Controller Machine { get; private set; }

        public override void Load()
        {
            this.Machine = new Z1Controller(PluginLog.Info, this.SaveSettings);
            this.Machine.Changed += this.UpdatePluginStatus;
            this._searchSince = Environment.TickCount64;
            this.Machine.Start(this.LoadSettings(), this.GetPluginDataDirectory());
            this.UpdatePluginStatus();
            this._statusTimer = new System.Threading.Timer(_ => this.UpdatePluginStatus(), null, 2000, 2000);
            PluginLog.Info($"Z1Jog loaded, version {this.Assembly.GetName().Version}");
        }

        public override void Unload()
        {
            this._statusTimer?.Dispose();
            this._statusTimer = null;
            this.Machine?.Dispose();
            this.Machine = null;
        }

        private Z1Settings LoadSettings()
        {
            var s = new Z1Settings();
            String v;
            if (this.TryGetPluginSetting("host", out v))
            {
                s.Host = v ?? "";
            }
            if (this.TryGetPluginSetting("hostManual", out v))
            {
                s.HostManual = v == "1";
            }
            if (this.TryGetPluginSetting("machineName", out v))
            {
                s.MachineName = v ?? "";
            }
            if (this.TryGetPluginSetting("clickSound", out v))
            {
                s.Sound = v == "1";
            }
            if (this.TryGetPluginSetting("volume", out v) && Int32.TryParse(v, out var vol))
            {
                s.Volume = vol;
            }
            if (this.TryGetPluginSetting("ticks", out v) && Int32.TryParse(v, out var t))
            {
                s.TicksPerStep = t;
            }
            if (this.TryGetPluginSetting("damp", out v))
            {
                s.Damp = v != "0";
            }
            if (this.TryGetPluginSetting("invert", out v))
            {
                s.InvertDial = v == "1";
            }
            if (this.TryGetPluginSetting("axis", out v) && v?.Length == 1)
            {
                s.Axis = v[0];
            }
            if (this.TryGetPluginSetting("step", out v) && Double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var st))
            {
                s.Step = st;
            }
            PluginLog.Info($"settings: host='{s.Host}' manual={s.HostManual} name='{s.MachineName}' ticks={s.TicksPerStep} damp={s.Damp}");
            return s;
        }

        private void SaveSettings(Z1Settings s)
        {
            this.SetPluginSetting("host", s.Host ?? "", false);
            this.SetPluginSetting("hostManual", s.HostManual ? "1" : "0", false);
            this.SetPluginSetting("machineName", s.MachineName ?? "", false);
            this.SetPluginSetting("clickSound", s.Sound ? "1" : "0", false);
            this.SetPluginSetting("volume", s.Volume.ToString(CultureInfo.InvariantCulture), false);
            this.SetPluginSetting("ticks", s.TicksPerStep.ToString(CultureInfo.InvariantCulture), false);
            this.SetPluginSetting("damp", s.Damp ? "1" : "0", false);
            this.SetPluginSetting("invert", s.InvertDial ? "1" : "0", false);
            this.SetPluginSetting("axis", s.Axis.ToString(), false);
            this.SetPluginSetting("step", s.Step.ToString(CultureInfo.InvariantCulture), false);
        }

        private readonly Object _statusLock = new Object();

        private void UpdatePluginStatus()
        {
            // Called from the redraw timer and the status timer: one at a time, never throwing.
            if (!System.Threading.Monitor.TryEnter(this._statusLock))
            {
                return;
            }
            try
            {
                this.UpdatePluginStatusCore();
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"plugin status: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                System.Threading.Monitor.Exit(this._statusLock);
            }
        }

        private void UpdatePluginStatusCore()
        {
            var m = this.Machine;
            if (m == null)
            {
                return;
            }
            Loupedeck.PluginStatus status;
            String text;
            switch (m.Conn)
            {
                case ConnState.Connected:
                    this._searchSince = 0;
                    status = Loupedeck.PluginStatus.Normal;
                    text = null;
                    break;
                case ConnState.Stalled:
                    status = Loupedeck.PluginStatus.Warning;
                    text = "The Z1 is not answering right now (Wi-Fi).";
                    break;
                case ConnState.Connecting:
                case ConnState.Lost:
                    status = Loupedeck.PluginStatus.Warning;
                    text = $"No connection to {m.Link.Host ?? m.Settings.Host}" +
                        (String.IsNullOrEmpty(m.Link.LastError) ? "" : $" ({m.Link.LastError})") +
                        ". Is the Z1 on and on the same Wi-Fi? On macOS check System Settings > Privacy & Security > Local Network.";
                    break;
                default:
                    if (this._searchSince == 0)
                    {
                        this._searchSince = Environment.TickCount64;
                    }
                    status = Loupedeck.PluginStatus.Warning;
                    text = Environment.TickCount64 - this._searchSince > 15000
                        ? "No Makera Z1 found. Is it on and on the same Wi-Fi? On macOS allow Local Network access for Logi, or enter the IP in \"Z1 settings\"."
                        : "Looking for the Makera Z1 on the network…";
                    break;
            }
            var key = $"{status}|{text}";
            if (key == this._lastStatusText)
            {
                return;
            }
            this._lastStatusText = key;
            this.OnPluginStatusChanged(status, text);
        }
    }
}
