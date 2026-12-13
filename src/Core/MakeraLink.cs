// Connection to a stock Makera Z1 over Wi-Fi (TCP 2222).
// Ported (and trimmed to what jogging needs) from jimmyvegas29/makera-z1-pendant (MIT),
// link/makera/MakeraLink.kt.
//
// Flow control: lines go out one at a time (window 2) and each waits for its "ok"/"error".
// A status query ('?') goes out every PollMs (50 ms while jogging). No status for 1.5 s:
//   * if a line may not have reached the machine yet, the socket is reset at once (linger 0), so
//     that line can't run late when the machine wakes up;
//   * otherwise the link is Stalled: nothing more is sent until the machine answers again.
// After 25 s of silence the socket is dropped and the link reconnects.

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Sockets;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    public enum ConnState
    {
        Disconnected,
        Connecting,
        Connected,
        Stalled,
        Lost,
    }

    public sealed class MakeraLink : IDisposable
    {
        private const Int32 Window = 2;
        private const Int64 AckTimeoutMs = 4000;
        private const Int64 StallMs = 1500;
        private const Int64 GiveUpMs = 25000;

        private static readonly Regex GcodeLine = new Regex(@"^\s*(\$|[GMTFSXYZABN]\s*[-+.\d])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly Object _lock = new Object();
        private readonly Object _writeLock = new Object();
        private readonly LinkedList<Pending> _queue = new LinkedList<Pending>();
        private readonly LinkedList<Pending> _inFlight = new LinkedList<Pending>();
        private readonly Action<String> _log;

        private volatile TcpClient _client;
        private volatile NetworkStream _stream;
        private Thread _runThread;
        private volatile Int32 _generation;

        private Int64 _pollMs = 200;
        private Int64 _queryAt;
        private Int64 _lastStatusAt;
        private Int64 _firstQueryAt;
        private Int64 _reachedAt;

        public MakeraLink(Action<String> log = null) => this._log = log ?? (_ => { });

        public event Action<ConnState> ConnChanged;
        public event Action<MachineStatus> StatusReceived;
        /// <summary>Text lines from the machine that aren't status ("ok" of quiet lines excluded).</summary>
        public event Action<String> MessageReceived;

        public ConnState Conn { get; private set; } = ConnState.Disconnected;
        public MachineStatus Status { get; private set; }
        public Int32? LatencyMs { get; private set; }
        public String Host { get; private set; }
        public Int32 Port { get; private set; }
        public String LastError { get; private set; }

        public Int32 PendingLines
        {
            get
            {
                lock (this._lock)
                {
                    return this._queue.Count + this._inFlight.Count;
                }
            }
        }

        public static Int64 Now => Environment.TickCount64;

        public void SetPollIntervalMs(Int64 ms) => Interlocked.Exchange(ref this._pollMs, Math.Clamp(ms, 40, 2000));

        public void Connect(String host, Int32 port = Frame.TcpPort)
        {
            this.Disconnect();
            this.Host = host;
            this.Port = port;
            var gen = Interlocked.Increment(ref this._generation);
            this._runThread = new Thread(() => this.RunLoop(gen, host, port)) { IsBackground = true, Name = "Z1Link" };
            this._runThread.Start();
        }

        public void Disconnect()
        {
            Interlocked.Increment(ref this._generation);
            this.CloseSocket();
            this.FailAll("disconnected");
            this.Status = null;
            this.LatencyMs = null;
            this.Host = null;
            this.SetConn(ConnState.Disconnected);
        }

        public void Dispose() => this.Disconnect();

        /// <summary>Queue one command line. [quiet] lines (jog moves) and their "ok"s stay out of MessageReceived.</summary>
        public void SendLine(String line, Boolean quiet = false, Action<Boolean, String> onAck = null)
        {
            if (this.Conn != ConnState.Connected)
            {
                var why = this.Conn == ConnState.Stalled ? "machine not answering" : "not connected";
                if (!quiet)
                {
                    this._log($"not sent ({why}): {line}");
                }
                onAck?.Invoke(false, why);
                return;
            }
            lock (this._lock)
            {
                this._queue.AddLast(new Pending(line, quiet, onAck));
            }
        }

        public void FeedHold() => this.SendRt(Frame.RtHold);

        /// <summary>'~' ends a feed hold. A file's M600 pause ("Pause") only ends with the "resume" command.</summary>
        public void Resume()
        {
            if (this.Status != null && this.Status.State.Equals("Pause", StringComparison.OrdinalIgnoreCase))
            {
                this.SendLine("resume");
            }
            else
            {
                this.SendRt(Frame.RtResume);
            }
        }

        /// <summary>Ctrl-X: stop motion now, flush queues. The machine is in Alarm afterwards ($X unlocks).</summary>
        public void Halt()
        {
            lock (this._lock)
            {
                this._queue.Clear();
            }
            this.SendRt(Frame.RtHalt);
        }

        private void SendRt(Byte ch)
        {
            if (this._stream != null)
            {
                this.SendRaw(Frame.Rt(ch));
            }
        }

        private void SetConn(ConnState s)
        {
            if (this.Conn == s)
            {
                return;
            }
            this.Conn = s;
            try
            {
                this.ConnChanged?.Invoke(s);
            }
            catch (Exception ex)
            {
                this._log($"ConnChanged handler: {ex.Message}");
            }
        }

        private void RunLoop(Int32 gen, String host, Int32 port)
        {
            var first = true;
            while (gen == this._generation)
            {
                this.SetConn(first ? ConnState.Connecting : ConnState.Lost);
                first = false;
                try
                {
                    var client = new TcpClient { NoDelay = true };
                    // Linger 0: closing the socket drops whatever it still holds unsent (a reset),
                    // so a jog line stuck in it can't reach the machine later.
                    client.LingerState = new LingerOption(true, 0);
                    var task = client.ConnectAsync(host, port);
                    if (!task.Wait(3000) || !client.Connected)
                    {
                        try { client.Dispose(); } catch { }
                        throw new LinkException("connect timeout");
                    }
                    if (gen != this._generation)
                    {
                        client.Dispose();
                        return;
                    }
                    this._client = client;
                    this._stream = client.GetStream();
                    this._lastStatusAt = Now;
                    this._reachedAt = 0;
                    var stream = this._stream;
                    var reader = new Thread(() => this.ReadLoop(stream)) { IsBackground = true, Name = "Z1Read" };
                    reader.Start();
                    this._queryAt = Now;
                    this._firstQueryAt = this._queryAt;
                    this.SendRaw(Frame.Rt(Frame.RtStatus));
                    var t0 = Now;
                    while (this.Status == null || this.Status.AtMs < t0)
                    {
                        if (Now - t0 > 2500)
                        {
                            throw new LinkException("no status reply");
                        }
                        if (gen != this._generation)
                        {
                            return;
                        }
                        Thread.Sleep(20);
                    }
                    this.LastError = null;
                    this.SetConn(ConnState.Connected);
                    this._log($"connected to {host}:{port}");
                    this.PumpLoop(gen);
                }
                catch (Exception ex)
                {
                    var msg = ex is AggregateException ag && ag.InnerException != null ? ag.InnerException.Message : ex.Message;
                    this.LastError = msg;
                    this._log($"link: {msg}");
                }
                if (gen != this._generation)
                {
                    return;
                }
                this.CloseSocket();
                this.FailAll("link lost");
                this.LatencyMs = null;
                this.SetConn(ConnState.Lost);
                Thread.Sleep(1500);
            }
        }

        private void PumpLoop(Int32 gen)
        {
            while (gen == this._generation && this._client != null && this._stream != null)
            {
                var now = Now;
                var silentMs = now - this._lastStatusAt;
                if (silentMs > GiveUpMs)
                {
                    throw new LinkException($"no status for {silentMs} ms");
                }
                var stalled = silentMs > StallMs;
                if (stalled && this.Conn == ConnState.Connected)
                {
                    Int32 unsure;
                    lock (this._lock)
                    {
                        unsure = this._inFlight.Count(p => p.SentAt >= this._reachedAt);
                    }
                    if (unsure > 0)
                    {
                        throw new LinkException($"no status for {silentMs} ms, {unsure} line(s) maybe not delivered: dropped");
                    }
                    this._log($"no status for {silentMs} ms: stalled");
                    this.SetConn(ConnState.Stalled);
                    this.LatencyMs = null;
                    this.FailQueued("machine not answering");
                }
                else if (!stalled && this.Conn == ConnState.Stalled)
                {
                    this._log("answering again");
                    this.SetConn(ConnState.Connected);
                }

                var poll = Interlocked.Read(ref this._pollMs);
                if ((this._queryAt == 0 && now - this._lastStatusAt >= poll) || (this._queryAt != 0 && now - this._queryAt > 600))
                {
                    this._queryAt = now;
                    if (this._firstQueryAt == 0)
                    {
                        this._firstQueryAt = now;
                    }
                    this.SendRaw(Frame.Rt(Frame.RtStatus));
                }

                Pending toSend = null;
                var acked = new List<Pending>();
                var timedOut = new List<String>();
                lock (this._lock)
                {
                    while (!stalled && this._inFlight.Count > 0 && now - this._inFlight.First.Value.SentAt > AckTimeoutMs)
                    {
                        var p = this._inFlight.First.Value;
                        this._inFlight.RemoveFirst();
                        timedOut.Add(p.Line);
                        acked.Add(p);
                    }
                    if (!stalled && this._queue.Count > 0 && this._inFlight.Count < Window)
                    {
                        var p = this._queue.First.Value;
                        this._queue.RemoveFirst();
                        p.SentAt = now;
                        // Shell commands reply with text and no "ok": don't wait for one.
                        if (GcodeLine.IsMatch(p.Line))
                        {
                            this._inFlight.AddLast(p);
                        }
                        else
                        {
                            acked.Add(p);
                        }
                        toSend = p;
                    }
                }
                // Outside the lock: never call out (log, callbacks) while holding it.
                foreach (var line in timedOut)
                {
                    this._log($"no ok for '{line}' in {AckTimeoutMs} ms");
                }
                foreach (var p in acked)
                {
                    p.OnAck?.Invoke(true, "");
                }
                if (toSend != null)
                {
                    this.SendRaw(Frame.Line(toSend.Line));
                    if (!toSend.Quiet)
                    {
                        this._log($"-> {toSend.Line}");
                    }
                }
                Thread.Sleep(toSend != null ? 1 : 5);
            }
        }

        private void ReadLoop(NetworkStream stream)
        {
            var dec = new FrameDecoder();
            var buf = new Byte[4096];
            try
            {
                while (true)
                {
                    var n = stream.Read(buf, 0, buf.Length);
                    if (n <= 0)
                    {
                        break;
                    }
                    dec.Feed(buf, n, this.OnPacket);
                }
            }
            catch (Exception)
            {
            }
            if (this._stream == stream)
            {
                this.CloseSocket();
            }
        }

        private void OnPacket(Byte type, Byte[] payload)
        {
            var now = Now;
            var text = Encoding.UTF8.GetString(payload);
            switch (type)
            {
                case Frame.StatusRes:
                    this._lastStatusAt = now;
                    if (this._queryAt != 0)
                    {
                        this.LatencyMs = (Int32)(now - this._queryAt);
                        this._queryAt = 0;
                    }
                    // Replies come in order: this answers the oldest query out, so everything sent
                    // before that query has reached the machine.
                    if (this._firstQueryAt != 0)
                    {
                        this._reachedAt = this._firstQueryAt;
                        this._firstQueryAt = 0;
                    }
                    var st = MachineStatus.Parse(text, now);
                    if (st != null)
                    {
                        this.Status = st;
                        try
                        {
                            this.StatusReceived?.Invoke(st);
                        }
                        catch (Exception ex)
                        {
                            this._log($"status handler: {ex.Message}");
                        }
                    }
                    break;
                case Frame.FirmVer:
                case Frame.DiagRes:
                    break;
                default:
                    foreach (var raw in text.Split('\n'))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0)
                        {
                            continue;
                        }
                        var isOk = line.StartsWith("ok", StringComparison.OrdinalIgnoreCase);
                        var isErr = line.StartsWith("error", StringComparison.OrdinalIgnoreCase);
                        if (isOk || isErr)
                        {
                            Pending p = null;
                            lock (this._lock)
                            {
                                if (this._inFlight.Count > 0)
                                {
                                    p = this._inFlight.First.Value;
                                    this._inFlight.RemoveFirst();
                                }
                            }
                            p?.OnAck?.Invoke(isOk, line);
                            if (isOk && p != null && p.Quiet)
                            {
                                continue;
                            }
                        }
                        try
                        {
                            this.MessageReceived?.Invoke(line);
                        }
                        catch (Exception ex)
                        {
                            this._log($"message handler: {ex.Message}");
                        }
                    }
                    break;
            }
        }

        private void SendRaw(Byte[] frame)
        {
            var s = this._stream;
            if (s == null)
            {
                return;
            }
            try
            {
                lock (this._writeLock)
                {
                    s.Write(frame, 0, frame.Length);
                    s.Flush();
                }
            }
            catch (Exception ex)
            {
                this._log($"send: {ex.Message}");
                this.CloseSocket();
            }
        }

        private void FailQueued(String why)
        {
            List<Pending> dropped;
            lock (this._lock)
            {
                dropped = this._queue.ToList();
                this._queue.Clear();
            }
            foreach (var p in dropped)
            {
                p.OnAck?.Invoke(false, why);
            }
        }

        private void FailAll(String why)
        {
            List<Pending> dropped;
            lock (this._lock)
            {
                dropped = this._inFlight.Concat(this._queue).ToList();
                this._inFlight.Clear();
                this._queue.Clear();
            }
            foreach (var p in dropped)
            {
                p.OnAck?.Invoke(false, why);
            }
        }

        private void CloseSocket()
        {
            var c = this._client;
            this._client = null;
            this._stream = null;
            try
            {
                c?.Client?.Close(0);
            }
            catch
            {
            }
            try
            {
                c?.Dispose();
            }
            catch
            {
            }
        }

        private sealed class Pending
        {
            public Pending(String line, Boolean quiet, Action<Boolean, String> onAck)
            {
                this.Line = line;
                this.Quiet = quiet;
                this.OnAck = onAck;
            }

            public String Line { get; }
            public Boolean Quiet { get; }
            public Action<Boolean, String> OnAck { get; }
            public Int64 SentAt { get; set; }
        }

        private sealed class LinkException : Exception
        {
            public LinkException(String msg)
                : base(msg)
            {
            }
        }
    }
}
