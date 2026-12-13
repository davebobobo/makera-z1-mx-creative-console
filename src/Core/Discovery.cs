// Finds Makera machines on the local network: they broadcast "name,ip,port,busy,state" to UDP 3333
// about once a second. Makera Studio listens on the same port, so the socket is bound with address
// reuse (on macOS .NET sets SO_REUSEADDR and SO_REUSEPORT for that).

namespace Loupedeck.Z1JogPlugin.Core
{
    using System;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;

    public sealed class Discovery : IDisposable
    {
        private readonly Action<String> _log;
        private Socket _socket;
        private Thread _thread;
        private volatile Boolean _running;

        public Discovery(Action<String> log = null) => this._log = log ?? (_ => { });

        /// <summary>Raised for every broadcast from a Makera machine.</summary>
        public event Action<DiscoveredMachine> Found;

        public Boolean IsRunning => this._running;

        public String LastError { get; private set; }

        public void Start(Int32 port = Frame.UdpDiscoveryPort)
        {
            if (this._running)
            {
                return;
            }
            try
            {
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                if (OperatingSystem.IsMacOS())
                {
                    try
                    {
                        // SO_REUSEPORT (SOL_SOCKET 0xffff, 0x0200 on macOS): share the port with Makera Studio.
                        s.SetRawSocketOption(0xffff, 0x0200, BitConverter.GetBytes(1));
                    }
                    catch (Exception ex)
                    {
                        this._log($"discovery: SO_REUSEPORT: {ex.Message}");
                    }
                }
                s.EnableBroadcast = true;
                s.ReceiveTimeout = 1000;
                s.Bind(new IPEndPoint(IPAddress.Any, port));
                this._socket = s;
                this._running = true;
                this.LastError = null;
                this._thread = new Thread(this.Loop) { IsBackground = true, Name = "Z1Discovery" };
                this._thread.Start();
                this._log($"listening for Makera broadcasts on UDP {port}");
            }
            catch (Exception ex)
            {
                this.LastError = ex.Message;
                this._log($"discovery: {ex.Message}");
                this.Stop();
            }
        }

        public void Stop()
        {
            this._running = false;
            try
            {
                this._socket?.Close();
            }
            catch
            {
            }
            this._socket = null;
        }

        public void Dispose() => this.Stop();

        private void Loop()
        {
            var buf = new Byte[1024];
            while (this._running)
            {
                try
                {
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    var n = this._socket.ReceiveFrom(buf, ref from);
                    if (n <= 0)
                    {
                        continue;
                    }
                    var m = DiscoveredMachine.Parse(Encoding.UTF8.GetString(buf, 0, n));
                    if (m == null || !m.Name.StartsWith("Makera", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    // Trust the sender address if the broadcast carries none usable.
                    if (!IPAddress.TryParse(m.Ip, out _) && from is IPEndPoint ep)
                    {
                        m.Ip = ep.Address.ToString();
                    }
                    this.Found?.Invoke(m);
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut || ex.SocketErrorCode == SocketError.WouldBlock)
                {
                }
                catch (Exception ex)
                {
                    if (this._running)
                    {
                        this.LastError = ex.Message;
                        this._log($"discovery: {ex.Message}");
                        Thread.Sleep(1000);
                    }
                }
            }
        }
    }
}
