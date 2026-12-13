namespace Loupedeck.Z1JogPlugin
{
    using System;
    using System.Globalization;

    internal enum MachineTone
    {
        Offline,
        Searching,
        Connecting,
        Ready,
        Running,
        Hold,
        Alarm,
        NoReply,
    }

    // Every key image of the plugin, on one grid (see KeyGrid): primary glyph or icon centred at 44 % height,
    // one bottom line (label, position or unit) on the 79 % baseline, nothing outside the safe area.
    // Colour language: orange fill = selected; green = ready / go; LED blue = moving; yellow = hold or
    // "press again"; red = stop / alarm; grey = not connected. All on-key text is English.
    // Thread-safe: no shared mutable state except the icon cache (concurrent, immutable entries).

    internal static class KeyArt
    {
        private static readonly String[] Again = { "AGAIN?" };

        // ---- Axis: letter + live work position. Selected = the jog wheel moves this axis.

        public static BitmapImage Axis(Int32 w, Int32 h, Char axis, String position, Boolean selected)
        {
            try
            {
                var g = new KeyGrid(w, h);
                var bg = selected ? KeyImage.Accent : KeyImage.Bg;
                using (var b = Begin(g, bg))
                {
                    var letter = Char.ToUpperInvariant(axis).ToString();
                    KeyImage.Primary(b, g, letter, KeyFace.Bold, g.U(0.36f), selected ? KeyImage.OnAccent : KeyImage.Fg);
                    Position(b, g, axis, position,
                        selected ? KeyImage.OnAccent : KeyImage.Data,
                        selected ? KeyImage.Mix(KeyImage.OnAccent, KeyImage.Accent, 0.45f) : KeyImage.Faint);
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Axis), ex, w, h, axis.ToString());
            }
        }

        // ---- Step size keys.

        public static BitmapImage Step(Int32 w, Int32 h, String step, Boolean selected)
        {
            try
            {
                var g = new KeyGrid(w, h);
                var bg = selected ? KeyImage.Accent : KeyImage.Bg;
                using (var b = Begin(g, bg))
                {
                    KeyImage.Primary(b, g, step ?? "", KeyFace.Bold, g.U(0.32f), selected ? KeyImage.OnAccent : KeyImage.Fg);
                    KeyImage.Label(b, g, selected ? KeyImage.Mix(KeyImage.OnAccent, KeyImage.Accent, 0.3f) : KeyImage.Dim, new[] { "mm" });
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Step), ex, w, h, step);
            }
        }

        /// <summary>Next larger (next) / smaller step. Shows the current step, the chevron says which way the key goes.</summary>
        public static BitmapImage StepCycle(Int32 w, Int32 h, String currentStep, Boolean next)
        {
            try
            {
                var g = new KeyGrid(w, h);
                using (var b = Begin(g, KeyImage.Bg))
                {
                    KeyImage.Primary(b, g, currentStep ?? "", KeyFace.Bold, g.U(0.32f), KeyImage.Fg);
                    IconLabel(b, g, next ? "up" : "down", KeyImage.Accent, new[] { "STEP" }, KeyImage.Dim);
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(StepCycle), ex, w, h, currentStep);
            }
        }

        // ---- Set work zero (press twice).

        public static BitmapImage Zero(Int32 w, Int32 h, String axes, Boolean armed)
        {
            try
            {
                var g = new KeyGrid(w, h);
                var bg = armed ? KeyImage.Yellow : KeyImage.Bg;
                var fg = armed ? KeyImage.OnAccent : KeyImage.Fg;
                using (var b = Begin(g, bg))
                {
                    var inner = Reticle(b, g, armed ? KeyImage.OnAccent : KeyImage.Dim);
                    var text = String.IsNullOrEmpty(axes) ? "0" : axes.ToUpperInvariant();
                    KeyImage.Primary(b, g, text, KeyFace.Bold, g.U(0.21f), fg, null, false, 0f, inner);
                    if (armed)
                    {
                        KeyImage.Label(b, g, KeyImage.OnAccent, Again, KeyFace.Bold, 1.2f);
                    }
                    else
                    {
                        KeyImage.Label(b, g, KeyImage.Dim, new[] { "SET ZERO", "ZERO" });
                    }
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Zero), ex, w, h, axes);
            }
        }

        // ---- Machine commands.

        public static BitmapImage Machine(Int32 w, Int32 h, String action, MachineTone tone, Boolean armed)
        {
            try
            {
                var g = new KeyGrid(w, h);
                var off = IsDisconnected(tone);
                var a = (action ?? "").Trim().ToLowerInvariant();
                switch (a)
                {
                    case "stop":
                        return IconKey(g, KeyImage.Red, "stop", KeyImage.Fg, new[] { "STOP" }, KeyImage.Fg);
                    case "hold":
                        return tone == MachineTone.Hold
                            ? IconKey(g, KeyImage.Yellow, "hold", KeyImage.OnAccent, new[] { "HOLD" }, KeyImage.OnAccent)
                            : IconKey(g, KeyImage.Bg, "hold", off ? KeyImage.Faint : KeyImage.Yellow, new[] { "HOLD" }, off ? KeyImage.Faint : KeyImage.Dim);
                    case "resume":
                        return tone == MachineTone.Hold
                            ? IconKey(g, KeyImage.Green, "resume", KeyImage.OnAccent, new[] { "RESUME" }, KeyImage.OnAccent)
                            : IconKey(g, KeyImage.Bg, "resume", off ? KeyImage.Faint : KeyImage.Green, new[] { "RESUME" }, off ? KeyImage.Faint : KeyImage.Dim);
                    case "unlock":
                        return tone == MachineTone.Alarm
                            ? IconKey(g, KeyImage.Red, "unlock", KeyImage.Fg, new[] { "UNLOCK" }, KeyImage.Fg)
                            : Plain(g, "unlock", new[] { "UNLOCK" }, off);
                    case "zup":
                        return Plain(g, "zup", new[] { "Z UP" }, off);
                    case "home":
                        if (armed)
                        {
                            return ArmedKey(g, "home");
                        }
                        return tone == MachineTone.Running
                            ? IconKey(g, KeyImage.Bg, "home", KeyImage.LedBlue, new[] { "HOME" }, KeyImage.LedBlue)
                            : Plain(g, "home", new[] { "HOME" }, off);
                    case "gozero":
                        return armed ? ArmedKey(g, "gozero") : Plain(g, "gozero", new[] { "GO TO 0", "GO 0" }, off);
                    default:
                        using (var b = Begin(g, KeyImage.Bg))
                        {
                            KeyImage.Primary(b, g, a.ToUpperInvariant(), KeyFace.Bold, g.U(0.16f), off ? KeyImage.Faint : KeyImage.Fg, g.U(0.5f));
                            return b.ToImage();
                        }
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Machine), ex, w, h, action);
            }
        }

        // ---- Connection / machine state.

        public static BitmapImage Status(Int32 w, Int32 h, MachineTone tone)
        {
            try
            {
                var g = new KeyGrid(w, h);
                const Single Cap = 1.1f;
                switch (tone)
                {
                    case MachineTone.Ready:
                        return IconKey(g, KeyImage.Green, "check", KeyImage.OnAccent, new[] { "READY" }, KeyImage.OnAccent, Cap);
                    case MachineTone.Running:
                        return IconKey(g, KeyImage.Blue, "spin", KeyImage.Fg, new[] { "RUNNING", "RUN" }, KeyImage.Fg, Cap);
                    case MachineTone.Hold:
                        return IconKey(g, KeyImage.Yellow, "hold", KeyImage.OnAccent, new[] { "HOLD" }, KeyImage.OnAccent, Cap);
                    case MachineTone.Alarm:
                        return IconKey(g, KeyImage.Red, "alarm", KeyImage.Fg, new[] { "ALARM" }, KeyImage.Fg, Cap);
                    case MachineTone.NoReply:
                        return IconKey(g, KeyImage.Bg, "noreply", KeyImage.Yellow, new[] { "NO REPLY" }, KeyImage.Yellow, Cap);
                    case MachineTone.Searching:
                        return IconKey(g, KeyImage.Bg, "search", KeyImage.LedBlue, new[] { "SEARCHING", "SEARCH" }, KeyImage.LedBlue, Cap);
                    case MachineTone.Connecting:
                        return IconKey(g, KeyImage.Bg, "connecting", KeyImage.LedBlue, new[] { "CONNECTING", "CONNECT" }, KeyImage.LedBlue, Cap, KeyImage.Faint);
                    default:
                        return IconKey(g, KeyImage.Bg, "offline", KeyImage.Dim, new[] { "OFFLINE" }, KeyImage.Dim, Cap);
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Status), ex, w, h, tone.ToString().ToUpperInvariant());
            }
        }

        /// <summary>Settings (gear). A small status lamp on the gear shows the machine state.</summary>
        public static BitmapImage Settings(Int32 w, Int32 h, MachineTone tone)
        {
            try
            {
                var g = new KeyGrid(w, h);
                using (var b = Begin(g, KeyImage.Bg))
                {
                    var px = IconPx(g);
                    Icons.Draw(b, "gear", g.Cx, g.Pc, px, KeyImage.Fg);
                    KeyImage.Label(b, g, KeyImage.Dim, new[] { "SETTINGS", "SETUP" });

                    // Lamp on the gear's lower right, knocked out of the gear with a graphite ring.
                    var r = Math.Max(2.5f, g.U(0.048f));
                    var lx = g.Cx + (px * 0.30f);
                    var ly = g.Pc + (px * 0.30f);
                    b.FillCircle(lx, ly, r + Math.Max(1.5f, g.U(0.022f)), KeyImage.Bg);
                    if (IsDisconnected(tone) && tone != MachineTone.NoReply)
                    {
                        b.FillCircle(lx, ly, r, tone == MachineTone.Offline ? KeyImage.Faint : KeyImage.LedBlue);
                        if (tone == MachineTone.Offline)
                        {
                            b.FillCircle(lx, ly, Math.Max(1f, r * 0.45f), KeyImage.Bg);
                        }
                    }
                    else
                    {
                        b.FillCircle(lx, ly, r, ToneColor(tone));
                    }
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Settings), ex, w, h, "SETTINGS");
            }
        }

        // ---- Adjustments (dial / roller).

        /// <summary>Jog wheel: hand-wheel ring around the axis letter, step below.</summary>
        public static BitmapImage Dial(Int32 w, Int32 h, Char axis, String step)
        {
            try
            {
                var g = new KeyGrid(w, h);
                using (var b = Begin(g, KeyImage.Bg))
                {
                    var labelTop = g.LabelBase - g.LabelCap;
                    var px = (Int32)Math.Round(g.U(g.S >= 70 ? 0.47f : 0.42f));
                    var outer = px * 11.8f / 24f;
                    var cy = Math.Min(g.Pc, labelTop - g.U(0.045f) - outer);
                    Icons.Draw(b, "dial", g.Cx, cy, px, KeyImage.Accent);
                    var inner = px * 7.9f / 24f;
                    KeyImage.Primary(b, g, Char.ToUpperInvariant(axis).ToString(), KeyFace.Bold, Math.Min(g.U(0.20f), inner * 1.2f), KeyImage.Fg, cy);
                    KeyImage.Label(b, g, KeyImage.Data, new[] { String.IsNullOrEmpty(step) ? "" : step + " mm", step ?? "" });
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(Dial), ex, w, h, axis.ToString());
            }
        }

        /// <summary>Roller "step size (turn)": current step, up/down chevrons.</summary>
        public static BitmapImage StepDial(Int32 w, Int32 h, String step)
        {
            try
            {
                var g = new KeyGrid(w, h);
                using (var b = Begin(g, KeyImage.Bg))
                {
                    KeyImage.Primary(b, g, step ?? "", KeyFace.Bold, g.U(0.32f), KeyImage.Fg);
                    IconLabel(b, g, "updown", KeyImage.Accent, new[] { "STEP mm", "STEP" }, KeyImage.Dim);
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                return Fail(nameof(StepDial), ex, w, h, step);
            }
        }

        // ---- Mapping helpers for callers

        /// <summary>Not talking to the machine (Offline, Searching, Connecting, NoReply).</summary>
        public static Boolean IsDisconnected(MachineTone tone) =>
            tone == MachineTone.Offline || tone == MachineTone.Searching || tone == MachineTone.Connecting || tone == MachineTone.NoReply;

        /// <summary>The colour that stands for a state (lamps, accents).</summary>
        public static BitmapColor ToneColor(MachineTone tone)
        {
            switch (tone)
            {
                case MachineTone.Ready:
                    return KeyImage.Green;
                case MachineTone.Running:
                    return KeyImage.LedBlue;
                case MachineTone.Hold:
                case MachineTone.NoReply:
                    return KeyImage.Yellow;
                case MachineTone.Alarm:
                    return KeyImage.Red;
                case MachineTone.Searching:
                case MachineTone.Connecting:
                    return KeyImage.LedBlue;
                default:
                    return KeyImage.Faint;
            }
        }

        // ---- Building blocks

        private static BitmapBuilder Begin(KeyGrid g, BitmapColor bg)
        {
            var b = new BitmapBuilder(g.W, g.H);
            b.Clear(bg);
            return b;
        }

        private static Int32 IconPx(KeyGrid g) => Math.Max(12, (Int32)Math.Round(g.U(0.40f)));

        private static BitmapImage IconKey(KeyGrid g, BitmapColor bg, String icon, BitmapColor iconColor, String[] label, BitmapColor labelColor, Single capScale = 1f, BitmapColor? dim = null)
        {
            using (var b = Begin(g, bg))
            {
                Icons.Draw(b, icon, g.Cx, g.Pc, IconPx(g), iconColor, bg, dim);
                KeyImage.Label(b, g, labelColor, label, KeyFace.Bold, capScale);
                return b.ToImage();
            }
        }

        private static BitmapImage Plain(KeyGrid g, String icon, String[] label, Boolean off) =>
            IconKey(g, KeyImage.Bg, icon, off ? KeyImage.Faint : KeyImage.Fg, label, off ? KeyImage.Faint : KeyImage.Dim);

        /// <summary>First press done: yellow key, the action's icon, "AGAIN?".</summary>
        private static BitmapImage ArmedKey(KeyGrid g, String icon)
        {
            using (var b = Begin(g, KeyImage.Yellow))
            {
                Icons.Draw(b, icon, g.Cx, g.Pc, IconPx(g), KeyImage.OnAccent, KeyImage.Yellow);
                KeyImage.Label(b, g, KeyImage.OnAccent, Again, KeyFace.Bold, 1.2f);
                return b.ToImage();
            }
        }

        /// <summary>Bottom line with a small icon in front of the text (icon in the text's cap band).</summary>
        private static void IconLabel(BitmapBuilder b, KeyGrid g, String icon, BitmapColor iconColor, String[] texts, BitmapColor textColor)
        {
            var cap = g.LabelCap;
            var px = Math.Max(8, (Int32)Math.Round(cap * 2.3f));
            var iconW = px * 0.5f;                       // the chevrons use the middle half of their box
            var gap = Math.Max(2f, cap * 0.45f);
            var fit = KeyImage.FitLabel(g, texts, KeyFace.Bold, 1f, iconW + gap);
            var total = iconW + gap + fit.Width;
            var left = g.Cx - (total / 2f);
            var capMid = g.LabelBase - (KeyImage.CapOf(KeyFace.Bold, fit.Size) / 2f);
            Icons.Draw(b, icon, left + (iconW / 2f), capMid, px, iconColor);
            KeyImage.Text(b, fit.Text, left + iconW + gap + (fit.Width / 2f), g.LabelBase, fit.Size, textColor, KeyFace.Bold, fit.Tracking);
        }

        /// <summary>Corner brackets framing the primary zone ("work origin" reticle). Returns the free inner width.</summary>
        private static Single Reticle(BitmapBuilder b, KeyGrid g, BitmapColor color)
        {
            var t = Math.Max(1, (Int32)Math.Round(g.U(0.024f)));
            var arm = Math.Max(3, (Int32)Math.Round(g.U(0.075f)));
            var halfW = (Int32)Math.Round(g.U(0.31f));
            var halfH = (Int32)Math.Round(g.U(0.18f));
            var cx = (Int32)Math.Round(g.Cx);
            var cy = (Int32)Math.Round(g.Pc);
            Int32 l = cx - halfW, r = cx + halfW, top = cy - halfH, bot = cy + halfH;
            b.FillRectangle(l, top, arm, t, color);
            b.FillRectangle(l, top, t, arm, color);
            b.FillRectangle(r - arm, top, arm, t, color);
            b.FillRectangle(r - t, top, t, arm, color);
            b.FillRectangle(l, bot - t, arm, t, color);
            b.FillRectangle(l, bot - arm, t, arm, color);
            b.FillRectangle(r - arm, bot - t, arm, t, color);
            b.FillRectangle(r - t, bot - arm, t, arm, color);
            return (2 * (halfW - t)) - g.U(0.11f);
        }

        /// <summary>Work position on the bottom line: tabular figures; shrinks, then drops decimals rather than clip.</summary>
        private static void Position(BitmapBuilder b, KeyGrid g, Char axis, String raw, BitmapColor color, BitmapColor unknownColor)
        {
            var cap = Math.Max(KeyGrid.MinCap, g.U(0.115f));
            var text = CleanNumber(raw);
            if (text == null)
            {
                KeyImage.Text(b, "– – –", g.Cx, g.LabelBase, KeyImage.SizeForCap(KeyFace.Medium, cap), unknownColor, KeyFace.Medium);
                return;
            }
            if (Char.ToUpperInvariant(axis) == 'A' && !text.EndsWith("°", StringComparison.Ordinal))
            {
                text += "°";
            }
            var maxSize = KeyImage.SizeForCap(KeyFace.Medium, cap);
            var minSize = KeyImage.SizeForCap(KeyFace.Medium, KeyGrid.MinCap);
            var avail = g.SafeWidth(g.LabelBase - cap, g.LabelBase);
            var size = KeyImage.Fit(text, KeyFace.Medium, maxSize, avail, 0f, true, minSize);
            while (KeyImage.Width(text, KeyFace.Medium, size, 0f, true) > avail)
            {
                var shorter = DropDecimal(text);
                if (shorter == null)
                {
                    size = KeyImage.Fit(text, KeyFace.Medium, size, avail, 0f, true, 4);
                    break;
                }
                text = shorter;
                size = KeyImage.Fit(text, KeyFace.Medium, maxSize, avail, 0f, true, minSize);
            }
            KeyImage.Text(b, text, g.Cx, g.LabelBase, size, color, KeyFace.Medium, 0f, true);
        }

        private static String CleanNumber(String raw)
        {
            var t = (raw ?? "").Trim();
            if (t.Length == 0 || t.Trim('–', '—', '-', '−', '?', '.', ' ').Length == 0)
            {
                return null;
            }
            if (t[0] == '-')
            {
                t = "−" + t.Substring(1);
            }
            return t;
        }

        /// <summary>One decimal less, rounded ("−146.952" -> "−146.95"), or null if there is none to drop.</summary>
        private static String DropDecimal(String text)
        {
            var deg = text.EndsWith("°", StringComparison.Ordinal);
            var core = deg ? text.Substring(0, text.Length - 1) : text;
            var dot = core.IndexOf('.');
            if (dot < 0)
            {
                return null;
            }
            var decimals = core.Length - dot - 1;
            if (decimals < 1 || !Double.TryParse(core.Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                return null;
            }
            var s = Math.Round(v, decimals - 1, MidpointRounding.AwayFromZero).ToString("F" + (decimals - 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (s.StartsWith("-", StringComparison.Ordinal))
            {
                s = "−" + s.Substring(1);
            }
            return deg ? s + "°" : s;
        }

        private static BitmapImage Fail(String what, Exception ex, Int32 w, Int32 h, String text)
        {
            PluginLog.Warning($"KeyArt.{what}: {ex.Message}");
            return KeyImage.Fallback(w, h, text);
        }
    }
}
