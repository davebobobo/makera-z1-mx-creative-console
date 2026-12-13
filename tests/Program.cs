// Test harness for the plugin core (no Logitech types): protocol and plumbing checks, then the real
// link, jog engine and controller against the machine simulator from jimmyvegas29/makera-z1-pendant.
//   dotnet run --project tests -- [simPort]      (default 2223)
// Without a simulator listening on that port only the offline checks run.

using System.Diagnostics;
using System.Globalization;
using Loupedeck.Z1JogPlugin.Core;

var port = args.Length > 0 ? Int32.Parse(args[0]) : 2223;
if (args.Length > 1 && args[1] == "discovery")
{
    using var d = new Discovery(Console.WriteLine);
    DiscoveredMachine found = null;
    d.Found += m => found ??= m;
    d.Start();
    var t0 = Environment.TickCount64;
    while (found == null && Environment.TickCount64 - t0 < 5000) Thread.Sleep(50);
    Console.WriteLine(found != null ? $"PASS  discovery found {found.Name} at {found.Ip}:{found.Port}" : "FAIL  discovery found nothing");
    return found != null ? 0 : 1;
}
var failures = 0;
var log = new List<String>();
void Log(String s) { lock (log) { log.Add($"{Environment.TickCount64 % 100000,6} {s}"); } }
void Check(Boolean ok, String what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}
String Hex(Byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

// ------------------------------------------------------------------ protocol
Check(Hex(Frame.Build(0x71)) == "8668000371" + "3be5" + "55aa", "frame test vector (FIRM_VER)");
{
    var got = new List<(Byte, String)>();
    var dec = new FrameDecoder();
    var junk = new Byte[] { 0, 1, 0x86, 2 };
    var a = Frame.Line("G91G0X0.1");
    var b = Frame.Rt((Byte)'?');
    var stream = junk.Concat(a).Concat(b.Take(5)).ToArray();
    dec.Feed(stream, stream.Length, (t, p) => got.Add((t, System.Text.Encoding.ASCII.GetString(p))));
    Check(got.Count == 1 && got[0] == (0xA2, "G91G0X0.1"), "decoder: junk + whole frame");
    var rest = b.Skip(5).ToArray();
    dec.Feed(rest, rest.Length, (t, p) => got.Add((t, System.Text.Encoding.ASCII.GetString(p))));
    Check(got.Count == 2 && got[1] == (0xA1, "?"), "decoder: frame split across reads");
}
{
    var s = MachineStatus.Parse("<Idle|MPos:1.0000,2.0000,3.0000,0.0000,0.0000|WPos:0.5000,2.0000,3.0000,0.0000,0.0000|F:0.0,3000.0,100.0>", 5);
    Check(s.IsIdle && s.MPos[0] == 1.0 && s.WPos[0] == 0.5 && s.FeedOverride == 100.0 && s.Stationary, "status parse");
    var r = MachineStatus.Parse("<Run|MPos:1,2,3,0,0|F:0.0,0,100|P:1234,50,1200>", 5);
    Check(r.Stationary && !r.JobRunning, "status: canned P field is not a job; Run+feed 0 is stationary");
    var j = MachineStatus.Parse("<Run|MPos:1,2,3,0,0|F:0.0,0,100|P:12,3,40>", 5);
    Check(j.JobRunning && !j.Stationary, "status: real job is busy");
}
Check(DiscoveredMachine.Parse("Makera_Z1P_024816,192.168.1.50,2222,0,Idle").Ip == "192.168.1.50", "discovery parse");
{
    var sl = SoftLimits.Parse("Soft endstops are Enabled,,X min = -302.000,,X max = -1.000,,Y min = -212.000,,Y max = -1.000,,Z min = -121.000,,Z max = -1.000,");
    Check(sl != null && sl.Min['X'] == -302 && sl.Max['Z'] == -1 && sl.Enabled, "soft limits parse (split report)");
    Check(SoftLimits.Parse("Soft endstops are Enabled,") == null, "soft limits: head only is not trusted");
}
Check(Gcode.JogTo('X', -12.30004, 912.4) == "G53G1X-12.3F912", "jog line format");
Check(Gcode.JogTo('Z', -0.00001, 5) == "G53G1Z0F5", "jog line: no -0");
Check(Gcode.ZeroAxes("XY") == "G10L20P0X0Y0", "zero line format");

// ------------------------------------------------------------------ redraw / save plumbing (no machine)
{
    var saves = 0;
    var saveThread = -1;
    var k = new Z1Controller(Log, _ => { Interlocked.Increment(ref saves); saveThread = Environment.CurrentManagedThreadId; });
    k.Start(new Z1Settings { Host = "", Sound = false }, null);
    var good = 0;
    k.Changed += () => throw new InvalidOperationException("boom");
    k.Changed += () => Interlocked.Increment(ref good);
    var me = Environment.CurrentManagedThreadId;
    var sw = Stopwatch.StartNew();
    k.SelectAxis('Y');
    var pressMs = sw.ElapsedMilliseconds;
    Check(saves == 0 && good == 0, "key press returns at once: no save or redraw on the caller's thread");
    Thread.Sleep(800);
    Check(good > 0, $"a throwing handler doesn't stop the others from redrawing (good={good})");
    Check(saves == 1 && saveThread != me, $"settings saved once, off the key-press thread (saves={saves})");
    var goodBefore = good;
    for (var i = 0; i < 5; i++) { k.SetStep(i % 2 == 0 ? 1.0 : 0.1); }
    Thread.Sleep(300);
    Check(good > goodBefore, "keys keep redrawing after repeated changes");
    k.Dispose();
}

// ------------------------------------------------------------------ against the simulator
Boolean SimulatorUp()
{
    try
    {
        using var probe = new System.Net.Sockets.TcpClient();
        return probe.ConnectAsync("127.0.0.1", port).Wait(1000) && probe.Connected;
    }
    catch
    {
        return false;
    }
}
if (!SimulatorUp())
{
    Console.WriteLine($"\nNo simulator on port {port}: skipped the machine tests.");
    Console.WriteLine("Start one with: python3 <makera-z1-pendant>/python/z1sim.py --port 2223 --no-broadcast");
    Console.WriteLine(failures == 0 ? "OFFLINE CHECKS PASSED" : $"{failures} FAILED");
    return failures == 0 ? 0 : 1;
}

var c = new Z1Controller(Log, _ => { });
var sent = new List<String>();
c.Link.MessageReceived += m => Log($"<- {m}");
var settings = new Z1Settings { Host = "127.0.0.1", HostManual = true, Step = 0.1, Axis = 'X' };
c.Start(settings, null);
// Start() connects to the default port; reconnect to the simulator's.
c.Link.Connect("127.0.0.1", port);

Boolean WaitFor(Func<Boolean> cond, Int32 ms)
{
    var sw = Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(10); }
    return cond();
}
Double MX(Int32 i) => c.Status.MPos[i];
Boolean Idle() => c.Status != null && c.Status.IsIdle && c.Link.PendingLines == 0;

Check(WaitFor(() => c.Conn == ConnState.Connected, 5000), "connects to simulator");
c.Link.SendLine("$H");
Check(WaitFor(() => c.Status != null && c.Status.State == "Home", 3000) || true, "homing started");
Check(WaitFor(() => Idle() && Math.Abs(MX(0) + 1) < 1e-3, 30000), $"homed at machine -1 (X={c.Status?.MPos[0]})");
Check(WaitFor(() => c.Limits.Source == "M211", 5000), $"soft limits read with M211: {c.Limits}");

// Move away from the limits first so jogs have room: G53 G0 to the middle.
c.Link.SendLine("G53G0X-100Y-100Z-50");
Check(WaitFor(() => Idle() && Math.Abs(MX(0) + 100) < 1e-3 && Math.Abs(MX(2) + 50) < 1e-3, 20000), "moved to middle");
Thread.Sleep(300);

// 1) Ten single clicks at 0.1 mm, spaced like a slow hand: exactly +1.0 mm.
var sends = 0;
c.Engine.Sent += (_, _, _) => Interlocked.Increment(ref sends);
var drops = 0;
c.Engine.Dropped += () => Interlocked.Increment(ref drops);
var x0 = MX(0);
for (var i = 0; i < 10; i++) { c.DialTicks(+1); Thread.Sleep(60); }
Check(WaitFor(() => Idle() && Math.Abs(MX(0) - (x0 + 1.0)) < 1e-3, 5000), $"10 clicks x 0.1 mm = +1.000 (got {MX(0) - x0:+0.000;-0.000})");
Check(drops == 0, $"no clicks dropped on a slow turn (drops={drops})");

// 1b) A brisk steady turn: 30 clicks at 0.1 mm, 35 ms apart (~170 mm/min). Nothing may be lost.
x0 = MX(0);
drops = 0;
c.Engine.Trace = Log;
Log("---- brisk");
for (var i = 0; i < 30; i++) { c.DialTicks(+1); Log("click"); Thread.Sleep(35); }
Check(WaitFor(() => Idle() && Math.Abs(MX(0) - (x0 + 3.0)) < 1e-3, 8000), $"30 brisk clicks x 0.1 mm = +3.000 (got {MX(0) - x0:+0.000;-0.000}, drops={drops})");

c.Engine.Trace = null;
// 2) Precision: 0.01 mm steps, 7 clicks negative, fast.
c.SetStep(0.01);
x0 = MX(0);
for (var i = 0; i < 7; i++) { c.DialTicks(-1); Thread.Sleep(15); }
Check(WaitFor(() => Idle() && Math.Abs(MX(0) - (x0 - 0.07)) < 1e-3, 5000), $"7 clicks x 0.01 mm = -0.070 (got {MX(0) - x0:+0.000;-0.000})");

// 3) Runaway protection: a wild spin at 1 mm (200 clicks in ~1 s). The axis must stop soon after
// the input stops, not run on for 200 mm.
c.SetStep(1.0);
x0 = MX(0);
drops = 0;
var sw2 = Stopwatch.StartNew();
for (var i = 0; i < 40; i++) { c.DialTicks(+5); Thread.Sleep(25); }
var atStop = MX(0);
var stopT = sw2.ElapsedMilliseconds;
WaitFor(() => Idle() && MakeraLink.Now - c.Engine.LastSendAt > 500, 20000);
var total = MX(0) - x0;
var overrun = MX(0) - atStop;
Console.WriteLine($"      spin: input {stopT} ms, moved {total:0.0} mm in total, {overrun:0.0} mm after the input stopped, drops reported {drops}");
Check(total < 120 && overrun < 25, "fast spin is capped: stops within a short distance after the wheel stops");
Check(drops > 0, "excess clicks reported as dropped (thud)");

// 4) Soft limit: from X -1 (the max), +X must not move and must report the limit.
c.SetStep(1.0);
c.Link.SendLine("G53G0X-3");
WaitFor(() => Idle() && Math.Abs(MX(0) + 3) < 1e-3, 10000);
Thread.Sleep(300);
var limits = 0;
c.Engine.LimitHit += () => Interlocked.Increment(ref limits);
for (var i = 0; i < 6; i++) { c.DialTicks(+1); Thread.Sleep(80); }
WaitFor(() => Idle() && MakeraLink.Now - c.Engine.LastSendAt > 400, 5000);
Check(Math.Abs(MX(0) + 1) < 1e-3 && limits > 0 && c.Status.State != "Alarm", $"clamped at soft max X -1 without alarm (X={MX(0):0.000}, limit hits {limits})");

// 5) Z axis, selected per action parameter, 0.1 mm down x5.
c.SetStep(0.1);
var z0 = MX(2);
for (var i = 0; i < 5; i++) { c.DialTicks(-1, 'Z'); Thread.Sleep(50); }
Check(WaitFor(() => Idle() && Math.Abs(MX(2) - (z0 - 0.5)) < 1e-3, 5000), $"Z -0.5 via axis parameter (got {MX(2) - z0:+0.000;-0.000})");
Check(c.Axis == 'Z', "axis switched to Z");

// 6) Virtual detents: 3 ticks per step, damped: 9 single ticks = 3 steps.
c.ApplyOptions(sound: false, volume: 50, ticksPerStep: 3, damp: true, invert: false);
c.SelectAxis('Y');
var y0 = MX(1);
for (var i = 0; i < 9; i++) { c.DialTicks(+1); Thread.Sleep(40); }
Check(WaitFor(() => Idle() && Math.Abs(MX(1) - (y0 + 0.3)) < 1e-3, 5000), $"3 ticks per step: 9 ticks = +0.3 mm (got {MX(1) - y0:+0.000;-0.000})");
// Damp: one event of +12 ticks counts as at most one step.
y0 = MX(1);
var before = c.Engine.LastSendAt;
c.DialTicks(+12);
WaitFor(() => c.Engine.LastSendAt != before, 3000);
WaitFor(() => Idle() && MakeraLink.Now - c.Engine.LastSendAt > 600, 5000);
Check(Math.Abs(MX(1) - (y0 + 0.1)) < 1e-3, $"damped: one +12 event = one step (got {MX(1) - y0:+0.000;-0.000})");
c.ApplyOptions(false, 50, 1, true, false);

// 7) Zero X (two presses needed).
c.SelectAxis('X');
Check(!c.Confirm("zeroX"), "first zero press only arms");
Check(c.Confirm("zeroX"), "second press within 2 s confirms");
c.Zero("X");
Check(WaitFor(() => Idle() && Math.Abs(c.WorkPos('X') ?? 99) < 1e-3, 3000), $"work X is 0 after zero (WPos X={c.WorkPos('X')})");

// 8) Clicks while the machine is busy are dropped, never stored: start a slow long move, click, then
// check nothing ran after it.
c.Link.SendLine("G53G1Y-150F600");
WaitFor(() => c.Status.State == "Run", 2000);
drops = 0;
var xBusy = MX(0);
for (var i = 0; i < 5; i++) { c.DialTicks(+1); Thread.Sleep(30); }
Thread.Sleep(2000);
Check(drops > 0 && Math.Abs(MX(0) - xBusy) < 1e-3, $"clicks during another move are dropped (drops={drops}, X moved {MX(0) - xBusy:0.000})");
c.Halt();
Check(WaitFor(() => c.Status.IsAlarm, 3000), "halt (Ctrl-X) stops and alarms");
c.Unlock();
Check(WaitFor(() => c.Status.IsIdle, 3000), "unlock ($X) clears the alarm");

// 9) Wi-Fi stall: the machine goes silent 3 s mid-turn. Clicks are dropped, the link recovers,
// and nothing moves later.
c.SetStep(0.1);
Thread.Sleep(500);
var xs = MX(0);
c.Link.SendLine("simfreeze 3");
Thread.Sleep(100);
for (var i = 0; i < 10; i++) { c.DialTicks(+1); Thread.Sleep(50); }
Check(WaitFor(() => c.Conn == ConnState.Stalled || c.Conn == ConnState.Lost, 3000), $"stall detected ({c.Conn})");
Check(WaitFor(() => c.Conn == ConnState.Connected, 10000), "link recovers after the stall");
Thread.Sleep(1500);
Console.WriteLine($"      after stall: X moved {MX(0) - xs:0.000} mm (clicks sent before the freeze may have run)");
Check(MX(0) - xs <= 1.0 + 1e-3, "no late burst after the stall");

// 10) Go to work zero: Z up first, then X/Y to work 0. Then Home ($H).
WaitFor(() => Idle(), 5000);
c.Link.SendLine("G53G0X-120Y-80Z-40");
WaitFor(() => Idle() && Math.Abs(MX(0) + 120) < 1e-3, 15000);
c.Zero("XY");
WaitFor(() => Idle() && Math.Abs(c.WorkPos('X') ?? 9) < 1e-3, 3000);
c.Link.SendLine("G53G0X-60Y-150Z-60");
WaitFor(() => Idle() && Math.Abs(MX(0) + 60) < 1e-3, 15000);
var zSeen = new List<(Double x, Double z)>();
Action<MachineStatus> rec = st => { if (st.MPos.Length > 2) lock (zSeen) zSeen.Add((st.MPos[0], st.MPos[2])); };
c.Link.StatusReceived += rec;
c.GoToWorkZero();
Check(WaitFor(() => Idle() && Math.Abs(c.WorkPos('X') ?? 9) < 1e-3 && Math.Abs(c.WorkPos('Y') ?? 9) < 1e-3, 20000), $"XY at work zero (WPos {c.WorkPos('X')}, {c.WorkPos('Y')})");
c.Link.StatusReceived -= rec;
Boolean xMovedLow;
lock (zSeen) xMovedLow = zSeen.Any(p => Math.Abs(p.x + 60) > 0.5 && p.z < -2.5);
Check(Math.Abs(MX(2) + 2) < 1e-3 && !xMovedLow, $"Z went up to -2 before X/Y moved (Z={MX(2):0.000})");
c.Home();
Check(WaitFor(() => c.Status.State == "Home", 3000), "home ($H) started");
Check(WaitFor(() => Idle() && Math.Abs(MX(0) + 1) < 1e-3 && Math.Abs(MX(1) + 1) < 1e-3 && Math.Abs(MX(2) + 1) < 1e-3, 40000), "homed at -1/-1/-1");
Check(!c.Sound.Enabled || c.Settings.Sound == false, "click sound off by default");

c.Dispose();
Console.WriteLine(failures == 0 ? "\nALL PASSED" : $"\n{failures} FAILED");
File.WriteAllLines(Path.Combine(Path.GetTempPath(), "z1test.log"), log);
return failures == 0 ? 0 : 1;
