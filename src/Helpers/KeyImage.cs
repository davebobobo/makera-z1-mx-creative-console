namespace Loupedeck.Z1JogPlugin
{
    using System;
    using System.Reflection;
    using System.Threading;

    // Drawing kit for the LCD keys: palette, the bundled typefaces with their measured metrics,
    // text set on an exact baseline, the key grid and the safe area.
    // KeyArt builds every key from these. The old Draw(...) overloads stay for existing callers.
    //
    // Text placement: BitmapBuilder.DrawText puts the baseline at boxTop + boxHeight / 2 + lineHeight / 2 + 1,
    // whatever the font size (measured on PluginApi 6.4). That is why big labels used to sit high.
    // Here every line is set by its baseline instead, so caps land exactly where the grid wants them.

    internal enum KeyFace
    {
        Bold,
        Medium,
    }

    internal static class KeyImage
    {
        // ---- Palette. Graphite and brushed-aluminium greys like the Z1 body, signal orange for selection,
        //      LED blue (the spindle light bar) for motion. Status colours are tuned for small LCDs.
        public static readonly BitmapColor Bg = new BitmapColor(0x1B, 0x1D, 0x21);        // graphite key face
        public static readonly BitmapColor Fg = new BitmapColor(0xF4, 0xF5, 0xF7);        // primary text / icons
        public static readonly BitmapColor Data = new BitmapColor(0xC9, 0xCD, 0xD3);      // live values (positions)
        public static readonly BitmapColor Dim = new BitmapColor(0x9A, 0xA0, 0xA8);       // labels (brushed aluminium)
        public static readonly BitmapColor Faint = new BitmapColor(0x5C, 0x61, 0x69);     // unavailable
        public static readonly BitmapColor Rule = new BitmapColor(0x3A, 0x3E, 0x45);      // hairlines
        public static readonly BitmapColor Accent = new BitmapColor(0xFF, 0x7A, 0x00);    // selected axis / step
        public static readonly BitmapColor OnAccent = new BitmapColor(0x17, 0x18, 0x1B);  // text on any light fill
        public static readonly BitmapColor Green = new BitmapColor(0x2E, 0xC8, 0x6E);     // ready / go
        public static readonly BitmapColor Blue = new BitmapColor(0x1E, 0x7F, 0xF2);      // running (fill, white on it)
        public static readonly BitmapColor LedBlue = new BitmapColor(0x4C, 0xA6, 0xFF);   // blue on graphite
        public static readonly BitmapColor Amber = new BitmapColor(0xFF, 0xB0, 0x1F);     // legacy name: caution
        public static readonly BitmapColor Red = new BitmapColor(0xE5, 0x30, 0x3A);       // stop / alarm
        public static readonly BitmapColor Yellow = new BitmapColor(0xFF, 0xC8, 0x1E);    // hold / press again
        public static readonly BitmapColor Grey = new BitmapColor(0x4A, 0x4E, 0x55);      // offline fill

        // ---- Legacy API: a big label and an optional small line, now on the KeyArt grid.

        public static BitmapImage Draw(PluginImageSize size, String big, String small, BitmapColor bg, BitmapColor fg, BitmapColor? smallColor = null)
        {
            var px = size == PluginImageSize.Width116 || size == PluginImageSize.Width116Pixels ? 116
                : size == PluginImageSize.Width60 || size == PluginImageSize.Width60Pixels ? 50
                : 80;
            return Draw(px, px, big, small, bg, fg, smallColor);
        }

        public static BitmapImage Draw(Int32 width, Int32 height, String big, String small, BitmapColor bg, BitmapColor fg, BitmapColor? smallColor = null)
        {
            try
            {
                // Light fill with light text (old callers): switch the text to dark.
                if (IsLight(bg) && IsLight(fg))
                {
                    fg = OnAccent;
                    smallColor = null;
                }
                var g = new KeyGrid(width, height);
                using (var b = new BitmapBuilder(width, height))
                {
                    b.Clear(bg);
                    if (String.IsNullOrEmpty(small))
                    {
                        Primary(b, g, big ?? "", KeyFace.Bold, g.U(0.32f), fg, g.S * 0.48f);
                    }
                    else
                    {
                        Primary(b, g, big ?? "", KeyFace.Bold, g.U(0.32f), fg);
                        Label(b, g, smallColor ?? Mix(fg, bg, 0.25f), new[] { small });
                    }
                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"KeyImage.Draw: {ex.Message}");
                return Fallback(width, height, big);
            }
        }

        // ---- Colour helpers

        public static Boolean IsLight(BitmapColor c) => (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B) > 140;

        /// <summary>a blended towards b by t (0 = a, 1 = b).</summary>
        public static BitmapColor Mix(BitmapColor a, BitmapColor b, Single t) => new BitmapColor(
            (Int32)Math.Round(a.R + ((b.R - a.R) * t)),
            (Int32)Math.Round(a.G + ((b.G - a.G) * t)),
            (Int32)Math.Round(a.B + ((b.B - a.B) * t)));

        public static String Hex(BitmapColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        // ---- Typefaces. Cera Compact Pro ships inside the Logi Plugin Service (PluginApi) and is used
        //      by name; if a service build lacks it we fall back to Brown (also bundled), then to the default font.

        private const String Chars = " 0123456789.,−-–?!°/+:·…ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz=()#%&'";

        // Advance widths per 1000 em for Chars, measured from the bundled fonts. Cap ratios below are measured
        // on rendered glyphs (the fonts' declared cap heights are a little low).
        private static readonly Int32[] CeraBoldW = { 253, 573, 363, 524, 492, 524, 505, 504, 473, 534, 506, 253, 253, 507, 308, 452, 417, 323, 347, 609, 507, 253, 253, 771, 592, 564, 626, 619, 515, 481, 649, 641, 261, 351, 606, 468, 717, 641, 676, 547, 676, 585, 514, 528, 630, 592, 923, 557, 561, 525, 494, 556, 491, 556, 507, 315, 557, 529, 245, 245, 511, 245, 807, 529, 538, 556, 556, 353, 421, 376, 525, 505, 772, 482, 506, 423, 507, 333, 333, 573, 789, 605, 274 };
        private static readonly Int32[] CeraMediumW = { 253, 562, 353, 511, 482, 510, 496, 494, 463, 523, 497, 253, 253, 507, 309, 453, 411, 303, 346, 587, 507, 253, 253, 761, 591, 559, 620, 616, 509, 475, 644, 635, 247, 343, 586, 459, 710, 635, 674, 534, 674, 573, 509, 524, 622, 591, 934, 550, 555, 520, 485, 555, 486, 555, 504, 297, 557, 520, 234, 234, 486, 234, 798, 520, 535, 555, 555, 341, 417, 359, 515, 496, 769, 466, 496, 415, 507, 318, 318, 556, 780, 583, 264 };
        private static readonly Int32[] BrownBoldW = { 242, 632, 386, 590, 597, 637, 574, 596, 540, 594, 596, 320, 332, 580, 440, 620, 529, 348, 422, 490, 580, 352, 281, 930, 692, 641, 711, 746, 559, 536, 749, 773, 303, 497, 670, 538, 858, 773, 796, 609, 800, 652, 557, 551, 748, 670, 979, 650, 653, 594, 624, 624, 543, 624, 550, 434, 624, 624, 282, 290, 567, 282, 954, 624, 594, 624, 624, 405, 459, 452, 615, 554, 818, 544, 582, 502, 580, 328, 328, 677, 899, 696, 240 };
        private static readonly Int32[] BrownMediumW = { 246, 628, 379, 579, 578, 622, 561, 588, 534, 588, 588, 311, 317, 572, 437, 592, 524, 339, 416, 482, 572, 339, 276, 911, 689, 636, 702, 746, 553, 528, 741, 774, 294, 489, 650, 532, 854, 774, 796, 604, 801, 642, 551, 546, 748, 667, 972, 632, 642, 589, 614, 614, 541, 614, 547, 418, 614, 614, 273, 281, 555, 273, 944, 614, 588, 614, 614, 393, 453, 437, 605, 535, 804, 534, 563, 499, 572, 323, 323, 683, 885, 694, 226 };
        private static readonly Int32[] BrownLightW = { 264, 620, 329, 559, 549, 590, 541, 555, 504, 570, 555, 290, 291, 540, 404, 554, 519, 309, 412, 446, 540, 300, 246, 810, 670, 629, 705, 743, 539, 506, 743, 772, 262, 472, 602, 518, 846, 772, 800, 592, 804, 621, 524, 512, 744, 648, 956, 580, 600, 563, 592, 592, 520, 592, 531, 349, 592, 585, 233, 241, 492, 233, 925, 585, 574, 592, 592, 345, 427, 373, 575, 507, 744, 470, 527, 477, 540, 287, 288, 624, 808, 687, 199 };

        private const Int32 LineH = 2;   // lineHeight passed to DrawText: baseline = top + boxH/2 + LineH/2 + 1

        private sealed class Face
        {
            // Font name for DrawText (null = service default).
            public String Name { get; set; }

            // Advance widths per 1000 em, indexed like Chars.
            public Int32[] W { get; set; }

            // Cap height / em.
            public Single Cap { get; set; }

            // Cell width of tabular figures.
            public Int32 TabDigit { get; set; }
        }

        private static readonly Lazy<Face[]> Faces = new Lazy<Face[]>(ResolveFaces, LazyThreadSafetyMode.ExecutionAndPublication);

        public static String FontFamily => Faces.Value[0].Name ?? "default";

        private static Face[] ResolveFaces()
        {
            var faces = PickFaces();
            PluginLog.Info($"Key art font: {faces[0].Name ?? "service default"}");
            return faces;
        }

        private static Face[] PickFaces()
        {
            if (FamilyOf("Cera Compact Pro Bold").Contains("Cera") && FamilyOf("Cera Compact Pro Medium").Contains("Cera"))
            {
                return new[] { MakeFace("Cera Compact Pro Bold", CeraBoldW, 0.70f), MakeFace("Cera Compact Pro Medium", CeraMediumW, 0.70f) };
            }
            if (FamilyOf("BrownLogitechPan-Bold").Contains("Brown") && FamilyOf("BrownLogitechPan-Medium").Contains("Brown"))
            {
                return new[] { MakeFace("BrownLogitechPan-Bold", BrownBoldW, 0.73f), MakeFace("BrownLogitechPan-Medium", BrownMediumW, 0.73f) };
            }
            var light = MakeFace(null, BrownLightW, 0.73f);
            return new[] { light, light };
        }

        private static Face MakeFace(String name, Int32[] w, Single cap)
        {
            // Tabular cell: 94 % of the widest digit (the widest one still clears its neighbours,
            // and a lone "1" doesn't open a hole).
            var tab = 0;
            for (var i = 1; i <= 10; i++)
            {
                tab = Math.Max(tab, w[i]);
            }
            return new Face { Name = name, W = w, Cap = cap, TabDigit = (Int32)Math.Round(tab * 0.94) };
        }

        // BitmapFonts.GetTypeface(name).FamilyName via reflection, so the plugin needs no SkiaSharp reference.
        private static String FamilyOf(String fontName)
        {
            try
            {
                var m = typeof(BitmapFonts).GetMethod("GetTypeface", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(String) }, null);
                var tf = m?.Invoke(null, new Object[] { fontName });
                return tf?.GetType().GetProperty("FamilyName")?.GetValue(tf) as String ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static Face F(KeyFace face) => Faces.Value[face == KeyFace.Bold ? 0 : 1];

        /// <summary>Cap height in px of the given face at a font size.</summary>
        public static Single CapOf(KeyFace face, Int32 size) => F(face).Cap * size;

        /// <summary>Font size whose cap height is closest to cap px.</summary>
        public static Int32 SizeForCap(KeyFace face, Single cap) => Math.Max(5, (Int32)Math.Round(cap / F(face).Cap));

        private static Int32 Adv(Face f, Char c, Boolean tabular)
        {
            if (tabular && c >= '0' && c <= '9')
            {
                return f.TabDigit;
            }
            var i = Chars.IndexOf(c);
            return i >= 0 ? f.W[i] : f.W[Chars.IndexOf('N')];
        }

        /// <summary>Width in px of text at a font size (tracking in em between letters).</summary>
        public static Single Width(String text, KeyFace face, Int32 size, Single tracking = 0f, Boolean tabular = false)
        {
            if (String.IsNullOrEmpty(text))
            {
                return 0;
            }
            var f = F(face);
            var units = 0;
            foreach (var c in text)
            {
                units += Adv(f, c, tabular);
            }
            return (units * size / 1000f) + (tracking * size * (text.Length - 1));
        }

        /// <summary>Largest font size not above maxSize at which text fits maxWidth (not below minSize).</summary>
        public static Int32 Fit(String text, KeyFace face, Int32 maxSize, Single maxWidth, Single tracking = 0f, Boolean tabular = false, Int32 minSize = 5)
        {
            var size = Math.Max(minSize, maxSize);
            while (size > minSize && Width(text, face, size, tracking, tabular) > maxWidth)
            {
                size--;
            }
            return size;
        }

        /// <summary>
        /// Draws text centred on cx with its baseline exactly on baseline (px).
        /// With tracking or tabular figures every character is placed on its own (no kerning, fixed cells).
        /// </summary>
        public static void Text(BitmapBuilder b, String text, Single cx, Int32 baseline, Int32 size, BitmapColor color, KeyFace face, Single tracking = 0f, Boolean tabular = false)
        {
            if (String.IsNullOrEmpty(text) || size <= 0)
            {
                return;
            }
            var f = F(face);
            if (tracking == 0f && !tabular)
            {
                var boxW = (Int32)Math.Ceiling(Width(text, face, size) * 1.4f) + (4 * size);
                boxW += boxW & 1;
                Glyphs(b, text, cx, baseline, size, boxW, color, f.Name);
                return;
            }
            var total = Width(text, face, size, tracking, tabular);
            var x = cx - (total / 2f);
            foreach (var c in text)
            {
                var adv = Adv(f, c, tabular) * size / 1000f;
                if (c != ' ')
                {
                    // Glyphs snap to whole pixels: put the box so that the glyph's own advance is centred
                    // on the cell and its origin lands on round(x) (one rounding, even spacing).
                    var own = Adv(f, c, false) * size / 1000f;
                    var origin = (Single)Math.Round(x + ((adv - own) / 2f));
                    var boxW = (2 * size) + 4;
                    var boxX = (Int32)Math.Round(origin - (boxW / 2f) + (own / 2f));
                    b.DrawText(c.ToString(), boxX, baseline - size - (LineH / 2) - 1, boxW, 2 * size, color, size, LineH, -1, f.Name);
                }
                x += adv + (tracking * size);
            }
        }

        private static void Glyphs(BitmapBuilder b, String s, Single cx, Int32 baseline, Int32 size, Int32 boxW, BitmapColor color, String fontName)
        {
            var boxH = 2 * size;
            var top = baseline - (boxH / 2) - (LineH / 2) - 1;
            var x = (Int32)Math.Round(cx - (boxW / 2f));
            b.DrawText(s, x, top, boxW, boxH, color, size, LineH, -1, fontName);
        }

        // ---- Grid and safe area. See KeyGrid.

        /// <summary>Big label with its cap height centred on centerY (default: the grid's primary centre), shrunk to the safe width.</summary>
        public static Int32 Primary(BitmapBuilder b, KeyGrid g, String text, KeyFace face, Single maxCap, BitmapColor color, Single? centerY = null, Boolean tabular = false, Single tracking = 0f, Single? maxWidth = null)
        {
            var cy = centerY ?? g.Pc;
            var maxSize = SizeForCap(face, maxCap);
            var avail = Math.Min(maxWidth ?? Single.MaxValue, g.SafeWidth(cy - (maxCap / 2f), cy + (maxCap / 2f)) - g.U(0.05f));
            var size = Fit(text, face, maxSize, avail, tracking, tabular, 5);
            var cap = CapOf(face, size);
            var baseline = (Int32)Math.Round(cy + (cap / 2f));
            Text(b, text, g.Cx, baseline, size, color, face, tracking, tabular);
            return size;
        }

        /// <summary>A bottom-line text chosen and sized to fit.</summary>
        public readonly struct LineFit
        {
            public LineFit(String text, Int32 size, Single width, Single tracking)
            {
                this.Text = text;
                this.Size = size;
                this.Width = width;
                this.Tracking = tracking;
            }

            public String Text { get; }

            public Int32 Size { get; }

            public Single Width { get; }

            public Single Tracking { get; }
        }

        /// <summary>
        /// Picks the first of texts that fits the bottom line's safe width (minus reserve px) at a legible size,
        /// else shrinks the last one until it fits. Uppercase text gets a little tracking.
        /// </summary>
        public static LineFit FitLabel(KeyGrid g, String[] texts, KeyFace face = KeyFace.Bold, Single capScale = 1f, Single reserve = 0f)
        {
            var cap = g.LabelCap * capScale;
            var size = SizeForCap(face, cap);
            var minSize = SizeForCap(face, Math.Min(cap, KeyGrid.MinCap));
            var avail = g.SafeWidth(g.LabelBase - cap, g.LabelBase) - reserve - g.U(0.03f);
            var tracking = g.S >= 70 ? 0.06f : 0.03f;
            String pick = null;
            var pickSize = minSize;
            foreach (var t in texts ?? Array.Empty<String>())
            {
                if (String.IsNullOrEmpty(t))
                {
                    continue;
                }
                var tr = HasLower(t) ? 0f : tracking;
                pick = t;
                pickSize = Fit(t, face, size, avail, tr, false, minSize);
                if (Width(t, face, pickSize, tr) <= avail)
                {
                    break;
                }
            }
            if (pick == null)
            {
                return new LineFit("", 0, 0, 0);
            }
            var trk = HasLower(pick) ? 0f : tracking;
            if (Width(pick, face, pickSize, trk) > avail)
            {
                pickSize = Fit(pick, face, pickSize, avail, trk, false, 4);
            }
            return new LineFit(pick, pickSize, Width(pick, face, pickSize, trk), trk);
        }

        /// <summary>Draws the bottom line (see FitLabel), centred, shifted by shiftX. Returns what was drawn.</summary>
        public static LineFit Label(BitmapBuilder b, KeyGrid g, BitmapColor fg, String[] texts, KeyFace face = KeyFace.Bold, Single capScale = 1f, Single reserve = 0f, Single shiftX = 0f)
        {
            var fit = FitLabel(g, texts, face, capScale, reserve);
            Text(b, fit.Text, g.Cx + shiftX, g.LabelBase, fit.Size, fg, face, fit.Tracking);
            return fit;
        }

        private static Boolean HasLower(String t)
        {
            foreach (var c in t)
            {
                if (Char.IsLower(c))
                {
                    return true;
                }
            }
            return false;
        }

        // ---- Fallback: plain key with a word in the default font. Never throws.

        public static BitmapImage Fallback(Int32 w, Int32 h, String text)
        {
            try
            {
                using (var b = new BitmapBuilder(Math.Max(1, w), Math.Max(1, h)))
                {
                    b.Clear(Bg);
                    if (!String.IsNullOrEmpty(text))
                    {
                        b.DrawText(text, 0, 0, w, h, Fg, Math.Max(8, Math.Min(w, h) / 5));
                    }
                    return b.ToImage();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Layout grid for one key, designed on 116 px and scaled. All keys share it, so labels, icons and
    /// values line up across the 3x3 keypad.
    ///
    /// Safe area (the image can land on any key, including the top corner keys whose outer top corner
    /// is rounded with a radius of about 25 % of the key):
    ///   - 12 % inset from every edge (116 px: 14 px, 80 px: 10 px, 50 px: 6 px);
    ///   - both TOP corners of that inset rectangle are rounded with radius 13 % (= 25 % key radius minus the inset);
    ///   - bottom corners are only inset (the device's normal ~8 % radius stays outside the 12 % inset).
    /// Vertical rhythm: primary glyph / icon centred at 44 % of the height, bottom line baseline at 79 %,
    /// bottom line cap height 10 % (never below 6 px).
    /// </summary>
    internal readonly struct KeyGrid
    {
        public const Single MinCap = 6f;      // smallest cap height still readable on the LCD

        public readonly Int32 W;
        public readonly Int32 H;
        public readonly Int32 S;              // design square (min of w, h)
        public readonly Single Ox;
        public readonly Single Oy;

        public KeyGrid(Int32 w, Int32 h)
        {
            this.W = Math.Max(1, w);
            this.H = Math.Max(1, h);
            this.S = Math.Min(this.W, this.H);
            this.Ox = (this.W - this.S) / 2f;
            this.Oy = (this.H - this.S) / 2f;
        }

        public Single K => this.S / 116f;

        /// <summary>Fraction of the key size in px.</summary>
        public Single U(Single fraction) => this.S * fraction;

        public Single Cx => this.W / 2f;

        public Single Inset => (Single)Math.Ceiling(this.S * 0.12f);

        public Single TopRadius => this.S * 0.13f;

        /// <summary>Centre line of primary labels and icons.</summary>
        public Single Pc => this.Oy + (this.S * 0.44f);

        /// <summary>Baseline of the bottom line (labels, positions, units).</summary>
        public Int32 LabelBase => (Int32)Math.Round(this.Oy + (this.S * 0.79f));

        /// <summary>Cap height of the bottom line.</summary>
        public Single LabelCap => Math.Max(MinCap, this.S * 0.10f);

        /// <summary>Half of the usable width at row y (0 outside the safe area).</summary>
        public Single SafeHalf(Single y)
        {
            var yy = y - this.Oy;
            var inset = this.Inset;
            if (yy < inset - 0.5f || yy > this.S - inset + 0.5f)
            {
                return 0f;
            }
            var half = (this.W / 2f) - this.Ox - inset;
            var r = this.TopRadius;
            var cy = inset + r;
            if (yy < cy)
            {
                var dy = Math.Min(r, cy - yy);
                half -= r - (Single)Math.Sqrt(Math.Max(0f, (r * r) - (dy * dy)));
            }
            return Math.Max(0f, half);
        }

        /// <summary>Usable width for something spanning rows top..bottom.</summary>
        public Single SafeWidth(Single top, Single bottom) => 2f * Math.Min(this.SafeHalf(top), this.SafeHalf(bottom));
    }
}
