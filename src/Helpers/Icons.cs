namespace Loupedeck.Z1JogPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Globalization;
    using System.Text;

    // Original line icons for the keys (drawn for this plugin, not taken from any icon set or brand).
    // 24 x 24 grid, 2.1 unit round strokes, transport symbols filled. Rasterised from SVG at the exact
    // pixel size and colour needed, cached as PNG bytes (immutable, so drawing is thread-safe).
    // VectorToBitmap renders a one-colour SVG as a white template and tints it, so every icon is a list of
    // one-colour layers separated by "||": a plain layer takes the icon colour, a layer starting with "B:" the
    // key background (knock-outs), "D:" the dimmed colour. Inside a layer 'C' just means "the layer colour".

    internal static class Icons
    {
        public const Single Stroke = 2.1f;

        private static readonly ConcurrentDictionary<String, Lazy<Byte[]>> Cache = new ConcurrentDictionary<String, Lazy<Byte[]>>();

        private static readonly ConcurrentDictionary<String, String> Shapes = new ConcurrentDictionary<String, String>
        {
            // House with eaves and a rounded door.
            ["home"] = "<path d='M3.9 11.6 12 4.7l8.1 6.9'/><path d='M6.3 9.8v8.9c0 .8.5 1.3 1.3 1.3h2.7v-4.3c0-.6.4-1 1-1h1.4c.6 0 1 .4 1 1V20h2.7c.8 0 1.3-.5 1.3-1.3V9.8'/>",

            // Transport: pause, play, stop.
            ["hold"] = "<rect x='6.3' y='5.2' width='4.2' height='13.6' rx='1.3' fill='C' stroke='none'/><rect x='13.5' y='5.2' width='4.2' height='13.6' rx='1.3' fill='C' stroke='none'/>",
            ["resume"] = "<path d='M8.3 5.9c0-.95 1.05-1.5 1.8-1l9.3 6.1c.7.45.7 1.5 0 1.95l-9.3 6.1c-.75.5-1.8-.05-1.8-1z' fill='C' stroke='none'/>",
            ["stop"] = "<rect x='5.9' y='5.9' width='12.2' height='12.2' rx='2.2' fill='C' stroke='none'/>",

            // Open padlock.
            ["unlock"] = "<rect x='5.2' y='10.9' width='13.6' height='9.4' rx='2.1'/><path d='M8.5 10.9V7.7a3.5 3.5 0 0 1 6.85-1.05'/><path d='M12 14.5v2.3'/>",

            // Arrow up against the top limit.
            ["zup"] = "<path d='M5.2 4.6h13.6'/><path d='M12 20V9.4'/><path d='M7.6 13.6 12 9.2l4.4 4.4'/>",

            // Work-coordinate axes with origin dot, arrow heading into the origin.
            ["gozero"] = "<path d='M4.8 4.2v15h15'/><circle cx='4.8' cy='19.2' r='1.9' fill='C' stroke='none'/><path d='M19.3 4.7 10.2 13.8'/><path d='M10.2 8.6v5.2h5.2'/>",

            // Status glyphs.
            ["check"] = "<circle cx='12' cy='12' r='8.9'/><path d='M8 12.3l2.7 2.7 5.4-5.6'/>",
            ["spin"] = "<path d='M19.7 11.2a7.8 7.8 0 0 0-14-3.9'/><path d='M4.3 12.8a7.8 7.8 0 0 0 14 3.9'/><path d='M5.3 3.7v3.9h3.9'/><path d='M18.7 20.3v-3.9h-3.9'/>",
            ["alarm"] = "<path d='M10.5 4.6 3.3 17.4c-.65 1.15.2 2.6 1.5 2.6h14.4c1.3 0 2.15-1.45 1.5-2.6L13.5 4.6c-.65-1.15-2.35-1.15-3 0z'/><path d='M12 9.6v4.2'/><circle cx='12' cy='16.9' r='1.25' fill='C' stroke='none'/>",
            ["online"] = "<circle cx='12' cy='18.6' r='1.6' fill='C' stroke='none'/><path d='M8.7 15.3a4.7 4.7 0 0 1 6.6 0'/><path d='M5.6 12.2a9.1 9.1 0 0 1 12.8 0'/><path d='M2.6 9.1a13.3 13.3 0 0 1 18.8 0'/>",
            ["offline"] = "<circle cx='12' cy='18.6' r='1.6' fill='C' stroke='none'/><path d='M8.7 15.3a4.7 4.7 0 0 1 6.6 0'/><path d='M5.6 12.2a9.1 9.1 0 0 1 12.8 0'/><path d='M2.6 9.1a13.3 13.3 0 0 1 18.8 0'/>||B:<path d='M4.6 3.6l14.8 16.6' stroke-width='5.6'/>||<path d='M4.6 3.6l14.8 16.6'/>",
            ["connecting"] = "<circle cx='12' cy='18.6' r='1.6' fill='C' stroke='none'/><path d='M8.7 15.3a4.7 4.7 0 0 1 6.6 0'/>||D:<path d='M5.6 12.2a9.1 9.1 0 0 1 12.8 0'/><path d='M2.6 9.1a13.3 13.3 0 0 1 18.8 0'/>",
            ["search"] = "<circle cx='10.4' cy='10.4' r='6.2'/><path d='M15 15l5 5'/>",
            ["noreply"] = "<path d='M6.4 3.9h11.2M6.4 20.1h11.2'/><path d='M7.7 3.9c0 4.5 4.3 5.2 4.3 8.1s-4.3 3.6-4.3 8.1M16.3 3.9c0 4.5-4.3 5.2-4.3 8.1s4.3 3.6 4.3 8.1'/>",

            // Small helpers.
            ["up"] = "<path d='M6.2 15.2 12 9.4l5.8 5.8'/>",
            ["down"] = "<path d='M6.2 8.8 12 14.6l5.8-5.8'/>",
            ["updown"] = "<path d='M7.3 9.3 12 4.6l4.7 4.7'/><path d='M7.3 14.7 12 19.4l4.7-4.7'/>",

            // Hand-wheel: solid rim inside a knurled (dashed) ring.
            ["dial"] = "<circle cx='12' cy='12' r='8.7' stroke-width='1.5'/><circle cx='12' cy='12' r='11' stroke-width='1.6' stroke-dasharray='0.95 1.93'/>",
            ["gear"] = GearShape(),
        };

        /// <summary>True if an icon of that name exists.</summary>
        public static Boolean Has(String name) => name != null && Shapes.ContainsKey(name);

        /// <summary>
        /// Draws icon name as a px x px square centred on (cx, cy). aux = background for knock-outs (default: none),
        /// dim = colour of dimmed parts. Returns false if it could not be drawn.
        /// </summary>
        public static Boolean Draw(BitmapBuilder b, String name, Single cx, Single cy, Int32 px, BitmapColor color, BitmapColor? aux = null, BitmapColor? dim = null)
        {
            var bytes = Png(name, color, aux ?? color, dim ?? color, px);
            if (bytes == null)
            {
                return false;
            }
            try
            {
                b.DrawImage(bytes, (Int32)Math.Round(cx - (px / 2f)), (Int32)Math.Round(cy - (px / 2f)), px, px);
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"icon {name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>The icon rendered at [px] x [px] in [color], or null if it can't be drawn.</summary>
        public static BitmapImage Get(String name, BitmapColor color, Int32 px)
        {
            var bytes = Png(name, color, color, color, px);
            return bytes == null ? null : BitmapImage.FromArray(bytes);
        }

        private static Byte[] Png(String name, BitmapColor c, BitmapColor bg, BitmapColor dim, Int32 px)
        {
            if (name == null || px <= 0 || !Shapes.TryGetValue(name, out var shape))
            {
                return null;
            }
            var key = $"{name}|{KeyImage.Hex(c)}|{KeyImage.Hex(bg)}|{KeyImage.Hex(dim)}|{px}";
            var lazy = Cache.GetOrAdd(key, _ => new Lazy<Byte[]>(() => Rasterize(name, shape, c, bg, dim, px)));
            var result = lazy.Value;
            if (result == null)
            {
                Cache.TryRemove(key, out _);
            }
            return result;
        }

        private static Byte[] Rasterize(String name, String shape, BitmapColor c, BitmapColor bg, BitmapColor dim, Int32 px)
        {
            try
            {
                var n = px.ToString(CultureInfo.InvariantCulture);
                var layers = shape.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
                using (var b = new BitmapBuilder(px, px))
                {
                    b.Clear(new BitmapColor(0, 0, 0, 0));
                    foreach (var layer in layers)
                    {
                        var color = c;
                        var body = layer;
                        if (layer.StartsWith("B:", StringComparison.Ordinal))
                        {
                            color = bg;
                            body = layer.Substring(2);
                        }
                        else if (layer.StartsWith("D:", StringComparison.Ordinal))
                        {
                            color = dim;
                            body = layer.Substring(2);
                        }
                        var svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='" + n + "' height='" + n +
                            "'><g fill='none' stroke='#FFFFFF' stroke-width='" + Stroke.ToString(CultureInfo.InvariantCulture) +
                            "' stroke-linecap='round' stroke-linejoin='round'>" + body.Replace("'C'", "'#FFFFFF'") + "</g></svg>";
                        var raster = BitmapImageExtensions.VectorToBitmap(BitmapImage.FromSvg(svg), px, px, color);
                        b.DrawImage(raster, 0, 0, px, px);
                    }
                    return b.ToImage().ToArray(BitmapImageFormat.Png);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"icon {name}: {ex.Message}");
                return null;
            }
        }

        // Eight-tooth gear outline with a centre hole, computed (not traced from any icon set).
        private static String GearShape()
        {
            const Int32 Teeth = 8;
            const Double Ro = 9.6;   // tooth tip radius
            const Double Ri = 7.1;   // root radius
            var step = 2 * Math.PI / Teeth;
            var tip = step * 0.2;    // half angle of the tooth top
            var root = step * 0.31;  // half angle of the tooth base
            var sb = new StringBuilder("<path d='");
            for (var i = 0; i < Teeth; i++)
            {
                var a = (i * step) - (Math.PI / 2);
                var p0 = P(Ri, a - root);
                var p1 = P(Ro, a - tip);
                var p2 = P(Ro, a + tip);
                var p3 = P(Ri, a + root);
                var next = P(Ri, a + step - root);
                sb.Append(i == 0 ? "M" : "L").Append(p0).Append('L').Append(p1)
                  .Append("A").Append(F(Ro)).Append(' ').Append(F(Ro)).Append(" 0 0 1 ").Append(p2)
                  .Append('L').Append(p3)
                  .Append("A").Append(F(Ri)).Append(' ').Append(F(Ri)).Append(" 0 0 1 ").Append(next);
            }
            sb.Append("Z'/><circle cx='12' cy='12' r='3.1'/>");
            return sb.ToString();

            String P(Double r, Double ang) => F(12 + (r * Math.Cos(ang))) + " " + F(12 + (r * Math.Sin(ang)));
            String F(Double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
