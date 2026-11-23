using System;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UwbPlugin.Core
{
    public interface ILineSource : IDisposable
    {
        event Action<string> LineReceived;
        event Action<string> StatusChanged;

        /// <summary>True while the port is open (serial) or the simulation runs.</summary>
        bool Connected { get; }
        long LineCount { get; }
        DateTime LastDataUtc { get; }

        void Start();
        void Stop();

        /// <summary>Sends a text line (CR LF appended) to the device. Returns false if not connected.</summary>
        bool Send(string text);
    }

    /// <summary>Reads lines from the MaUWB USB anchor and reconnects automatically.</summary>
    public sealed class SerialLineSource : ILineSource
    {
        private readonly string portName;
        private readonly int baud;
        private readonly bool dtr;
        private readonly string startupCommand;
        private CancellationTokenSource cts;
        private SerialPort activePort;
        private readonly object writeLock = new object();
        private long lineCount;
        private long lastDataTicks;
        private volatile bool connected;

        public event Action<string> LineReceived;
        public event Action<string> StatusChanged;

        public bool Connected => connected;
        public long LineCount => Interlocked.Read(ref lineCount);
        public DateTime LastDataUtc => new DateTime(Interlocked.Read(ref lastDataTicks), DateTimeKind.Utc);

        public SerialLineSource(string portName, int baud, bool dtr = true, string startupCommand = null)
        {
            this.portName = portName;
            this.baud = baud;
            this.dtr = dtr;
            this.startupCommand = startupCommand;
        }

        public static string[] GetPorts() => SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

        public void Start()
        {
            Stop();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            Task.Run(() => Run(token), token);
        }

        public void Stop()
        {
            cts?.Cancel();
            cts = null;
        }

        public bool Send(string text)
        {
            lock (writeLock)
            {
                var p = activePort;
                if (p == null || !p.IsOpen)
                    return false;
                try
                {
                    p.Write(text + "\r\n");
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        private void Run(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(portName))
                        throw new InvalidOperationException("kein COM-Port gewählt");

                    using (var port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
                    {
                        ReadTimeout = 200,
                        WriteTimeout = 500,
                        Encoding = Encoding.ASCII,
                        // native-USB boards (e.g. ESP32-S3) only send while DTR is asserted
                        DtrEnable = dtr,
                        RtsEnable = false
                    })
                    {
                        port.Open();
                        lock (writeLock) activePort = port;
                        connected = true;
                        StatusChanged?.Invoke("Verbunden mit " + portName);
                        if (!string.IsNullOrWhiteSpace(startupCommand))
                        {
                            token.WaitHandle.WaitOne(300); // let the device settle after opening
                            port.Write(startupCommand.Trim() + "\r\n");
                        }

                        var sb = new StringBuilder();
                        var buf = new byte[1024];
                        while (!token.IsCancellationRequested)
                        {
                            int n;
                            try
                            {
                                n = port.Read(buf, 0, buf.Length);
                            }
                            catch (TimeoutException)
                            {
                                continue;
                            }
                            if (n <= 0)
                                continue;

                            Interlocked.Exchange(ref lastDataTicks, DateTime.UtcNow.Ticks);
                            for (int i = 0; i < n; i++)
                            {
                                char ch = (char)buf[i];
                                if (ch == '\r' || ch == '\n')
                                {
                                    if (sb.Length > 0)
                                    {
                                        Interlocked.Increment(ref lineCount);
                                        LineReceived?.Invoke(sb.ToString());
                                        sb.Clear();
                                    }
                                }
                                else if (sb.Length < 2000)
                                {
                                    sb.Append(ch);
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    StatusChanged?.Invoke("Fehler an " + portName + ": " + e.Message + " (neuer Versuch ...)");
                    token.WaitHandle.WaitOne(2000);
                }
                finally
                {
                    lock (writeLock) activePort = null;
                    connected = false;
                }
            }
            StatusChanged?.Invoke("Gestoppt");
        }

        public void Dispose() => Stop();
    }

    /// <summary>Produces the same text lines as the hardware, for testing without devices.</summary>
    public sealed class SimulatorLineSource : ILineSource
    {
        private readonly Func<UwbConfig> getConfig;
        private CancellationTokenSource cts;
        private readonly Random rnd = new Random();
        private long lineCount;
        private long lastDataTicks;
        private volatile bool connected;

        public event Action<string> LineReceived;
        public event Action<string> StatusChanged;

        public bool Connected => connected;
        public long LineCount => Interlocked.Read(ref lineCount);
        public DateTime LastDataUtc => new DateTime(Interlocked.Read(ref lastDataTicks), DateTimeKind.Utc);

        public SimulatorLineSource(Func<UwbConfig> getConfig)
        {
            this.getConfig = getConfig;
        }

        public void Start()
        {
            Stop();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            Task.Run(() => Run(token), token);
        }

        public void Stop()
        {
            cts?.Cancel();
            cts = null;
        }

        public bool Send(string text) => false;

        private void Run(CancellationToken token)
        {
            connected = true;
            StatusChanged?.Invoke("Simulation läuft");
            var start = DateTime.UtcNow;
            int seq = 0;
            while (!token.IsCancellationRequested)
            {
                var cfg = getConfig();
                double t = (DateTime.UtcNow - start).TotalSeconds;
                double cx = (cfg.RoomXMin + cfg.RoomXMax) / 2, cy = (cfg.RoomYMin + cfg.RoomYMax) / 2;
                double rx = (cfg.RoomXMax - cfg.RoomXMin) * 0.4, ry = (cfg.RoomYMax - cfg.RoomYMin) * 0.4;

                int idx = 0;
                foreach (var tag in cfg.Tags.Where(x => x.Enabled))
                {
                    double ph = idx * 2.1;
                    double x = cx + rx * Math.Sin(t * 0.45 + ph);
                    double y = cy + ry * Math.Sin(t * 0.31 + ph * 1.3);
                    Interlocked.Exchange(ref lastDataTicks, DateTime.UtcNow.Ticks);
                    Interlocked.Increment(ref lineCount);
                    LineReceived?.Invoke(BuildLine(cfg, tag.TagId, seq, x, y));
                    idx++;
                }
                seq++;
                token.WaitHandle.WaitOne(50);
            }
            connected = false;
            StatusChanged?.Invoke("Gestoppt");
        }

        private string BuildLine(UwbConfig cfg, int tagId, int seq, double x, double y)
        {
            var anchors = cfg.Anchors.Take(8).ToList();
            var sb = new StringBuilder();
            int mask = 0;
            var r = new string[8];
            var ids = new string[8];
            for (int i = 0; i < 8; i++)
            {
                if (i < anchors.Count)
                {
                    var a = anchors[i];
                    double dz = cfg.TagHeight - a.Z;
                    double d = Math.Sqrt((x - a.X) * (x - a.X) + (y - a.Y) * (y - a.Y) + dz * dz);
                    d += (rnd.NextDouble() - 0.5) * 0.06; // +-3 cm noise
                    r[i] = Math.Max(1, (int)Math.Round(d / cfg.UnitMeters)).ToString();
                    ids[i] = a.Id.ToString();
                    mask |= 1 << a.Id;
                }
                else
                {
                    r[i] = "0";
                    ids[i] = "-1";
                }
            }
            sb.Append("AT+RANGE=tid:").Append(tagId)
              .Append(",mask:").Append(mask.ToString("x2"))
              .Append(",seq:").Append(seq)
              .Append(",range:(").Append(string.Join(",", r)).Append(")")
              .Append(",ancid:(").Append(string.Join(",", ids)).Append(")");
            return sb.ToString();
        }

        public void Dispose() => Stop();
    }
}
