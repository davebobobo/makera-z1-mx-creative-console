// Renders every KeyArt key in every state at 116, 80 and 50 px into <out>/<px>/<name>.png
// and writes <out>/manifest.tsv (group, name, caption) for compose.py.
using System.Text;
using Loupedeck;
using Loupedeck.Z1JogPlugin;

var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "keys");
var keys = new List<(string Group, string Name, string Caption, Func<int, int, BitmapImage> Draw)>();
void Add(string group, string name, string caption, Func<int, int, BitmapImage> draw) => keys.Add((group, name, caption, draw));

// Axis
Add("Axis", "axis_x_sel", "X selected", (w, h) => KeyArt.Axis(w, h, 'X', "−12.345", true));
Add("Axis", "axis_y", "Y", (w, h) => KeyArt.Axis(w, h, 'Y', "146.952", false));
Add("Axis", "axis_z", "Z", (w, h) => KeyArt.Axis(w, h, 'Z', "-3.100", false));
Add("Axis", "axis_a", "A (deg)", (w, h) => KeyArt.Axis(w, h, 'A', "−180.00", false));
Add("Axis", "axis_a_sel", "A selected", (w, h) => KeyArt.Axis(w, h, 'A', "0.00", true));
Add("Axis", "axis_x_unknown", "X unknown", (w, h) => KeyArt.Axis(w, h, 'X', "–", false));
Add("Axis", "axis_y_long", "Y long value", (w, h) => KeyArt.Axis(w, h, 'Y', "−1234.567", false));
// Steps
foreach (var s in new[] { "0.005", "0.01", "0.1", "1", "5" })
{
    Add("Step", $"step_{s}", s, (w, h) => KeyArt.Step(w, h, s, false));
}
foreach (var s in new[] { "0.005", "0.1", "5" })
{
    Add("Step", $"step_{s}_sel", s + " selected", (w, h) => KeyArt.Step(w, h, s, true));
}
Add("Step", "stepcycle_next", "step next", (w, h) => KeyArt.StepCycle(w, h, "0.1", true));
Add("Step", "stepcycle_prev", "step prev", (w, h) => KeyArt.StepCycle(w, h, "0.01", false));
// Zero
foreach (var a in new[] { "X", "Y", "Z", "XY", "XYZ" })
{
    Add("Zero", $"zero_{a}", $"zero {a}", (w, h) => KeyArt.Zero(w, h, a, false));
}
Add("Zero", "zero_XY_armed", "zero XY armed", (w, h) => KeyArt.Zero(w, h, "XY", true));
Add("Zero", "zero_Z_armed", "zero Z armed", (w, h) => KeyArt.Zero(w, h, "Z", true));
// Machine
Add("Machine", "hold", "hold", (w, h) => KeyArt.Machine(w, h, "hold", MachineTone.Running, false));
Add("Machine", "hold_inhold", "hold (in Hold)", (w, h) => KeyArt.Machine(w, h, "hold", MachineTone.Hold, false));
Add("Machine", "hold_off", "hold (offline)", (w, h) => KeyArt.Machine(w, h, "hold", MachineTone.Offline, false));
Add("Machine", "resume", "resume", (w, h) => KeyArt.Machine(w, h, "resume", MachineTone.Ready, false));
Add("Machine", "resume_inhold", "resume (in Hold)", (w, h) => KeyArt.Machine(w, h, "resume", MachineTone.Hold, false));
Add("Machine", "stop", "stop", (w, h) => KeyArt.Machine(w, h, "stop", MachineTone.Ready, false));
Add("Machine", "unlock", "unlock", (w, h) => KeyArt.Machine(w, h, "unlock", MachineTone.Ready, false));
Add("Machine", "unlock_alarm", "unlock (Alarm)", (w, h) => KeyArt.Machine(w, h, "unlock", MachineTone.Alarm, false));
Add("Machine", "zup", "Z up", (w, h) => KeyArt.Machine(w, h, "zup", MachineTone.Ready, false));
Add("Machine", "zup_off", "Z up (offline)", (w, h) => KeyArt.Machine(w, h, "zup", MachineTone.Offline, false));
Add("Machine", "home", "home", (w, h) => KeyArt.Machine(w, h, "home", MachineTone.Ready, false));
Add("Machine", "home_armed", "home armed", (w, h) => KeyArt.Machine(w, h, "home", MachineTone.Ready, true));
Add("Machine", "home_running", "home (Running)", (w, h) => KeyArt.Machine(w, h, "home", MachineTone.Running, false));
Add("Machine", "gozero", "go to zero", (w, h) => KeyArt.Machine(w, h, "gozero", MachineTone.Ready, false));
Add("Machine", "gozero_armed", "go to zero armed", (w, h) => KeyArt.Machine(w, h, "gozero", MachineTone.Ready, true));
// Status
foreach (var t in Enum.GetValues<MachineTone>())
{
    Add("Status", $"status_{t}", $"status {t}", (w, h) => KeyArt.Status(w, h, t));
}
// Settings
foreach (var t in new[] { MachineTone.Ready, MachineTone.Running, MachineTone.Alarm, MachineTone.Offline })
{
    Add("Settings", $"settings_{t}", $"settings {t}", (w, h) => KeyArt.Settings(w, h, t));
}
// Dials
Add("Dial", "dial_x", "dial X 0.1", (w, h) => KeyArt.Dial(w, h, 'X', "0.1"));
Add("Dial", "dial_z", "dial Z 0.005", (w, h) => KeyArt.Dial(w, h, 'Z', "0.005"));
Add("Dial", "stepdial", "step dial 0.01", (w, h) => KeyArt.StepDial(w, h, "0.01"));
// Legacy path (old callers, German strings until the actions switch to KeyArt)
Add("Legacy", "legacy_draw", "KeyImage.Draw", (w, h) => KeyImage.Draw(w, h, "X", "146.952", KeyImage.Bg, KeyImage.Fg, KeyImage.Dim));
Add("Legacy", "legacy_light", "Draw light bg", (w, h) => KeyImage.Draw(w, h, "Bereit", "Makera Z1", KeyImage.Green, KeyImage.Fg));

var manifest = new StringBuilder();
var sw = System.Diagnostics.Stopwatch.StartNew();
foreach (var px in new[] { 116, 80, 50 })
{
    var dir = Path.Combine(outDir, px.ToString());
    Directory.CreateDirectory(dir);
    foreach (var k in keys)
    {
        var img = k.Draw(px, px);
        if (img == null || img.Width != px || img.Height != px)
        {
            Console.WriteLine($"BAD {k.Name} @{px}: {(img == null ? "null" : $"{img.Width}x{img.Height}")}");
            continue;
        }
        File.WriteAllBytes(Path.Combine(dir, k.Name + ".png"), img.ToArray(BitmapImageFormat.Png));
    }
}
foreach (var k in keys)
{
    manifest.Append(k.Group).Append('\t').Append(k.Name).Append('\t').Append(k.Caption).Append('\n');
}
File.WriteAllText(Path.Combine(outDir, "manifest.tsv"), manifest.ToString());

// Thread-safety smoke test: draw everything from several threads at once.
var errors = 0;
Parallel.For(0, 8, i =>
{
    foreach (var k in keys)
    {
        try
        {
            if (k.Draw(i % 2 == 0 ? 116 : 50, i % 2 == 0 ? 116 : 50) == null) Interlocked.Increment(ref errors);
        }
        catch { Interlocked.Increment(ref errors); }
    }
});
// Robustness: odd inputs and sizes must never throw.
var odd = 0;
foreach (var (w, h) in new[] { (0, 0), (1, 1), (7, 7), (116, 80), (200, 200) })
{
    try
    {
        foreach (var img in new[]
        {
            KeyArt.Axis(w, h, '\0', null, true), KeyArt.Step(w, h, null, true), KeyArt.StepCycle(w, h, "", false),
            KeyArt.Zero(w, h, null, true), KeyArt.Machine(w, h, null, (MachineTone)99, true), KeyArt.Machine(w, h, "weird action", MachineTone.Ready, false),
            KeyArt.Status(w, h, (MachineTone)99), KeyArt.Settings(w, h, MachineTone.NoReply), KeyArt.Dial(w, h, 'q', null), KeyArt.StepDial(w, h, "123456789.123"),
        })
        {
            if (img == null)
            {
                odd++;
            }
        }
    }
    catch (Exception ex)
    {
        odd++;
        Console.WriteLine($"THROW {w}x{h}: {ex.Message}");
    }
}

Console.WriteLine($"oddInputNulls={odd} font={KeyImage.FontFamily} keys={keys.Count} parallelErrors={errors} time={sw.ElapsedMilliseconds}ms");
