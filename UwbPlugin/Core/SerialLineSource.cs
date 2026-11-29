using System;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;

namespace UwbPlugin.Core
{
    /// <summary>Reads lines from the MaUWB USB anchor and reconnects automatically.</summary>
    public sealed class SerialLineSource : LineSource
    {
        private readonly string portName;
        private readonly int baud;
        private readonly bool dtr;
        private readonly string startupCommand;
        private SerialPort activePort;
        private readonly object writeLock = new object();

        public SerialLineSource(string portName, int baud, bool dtr = true, string startupCommand = null)
        {
            this.portName = portName;
            this.baud = baud;
            this.dtr = dtr;
            this.startupCommand = startupCommand;
        }

        public static string[] GetPorts() => SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

        public override bool Send(string text)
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

        protected override void Run(CancellationToken token)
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
                        Connected = true;
                        Report("Verbunden mit " + portName);
                        if (!string.IsNullOrWhiteSpace(startupCommand))
                        {
                            token.WaitHandle.WaitOne(300); // let the device settle after opening
                            port.Write(startupCommand.Trim() + "\r\n");
                        }

                        ReadLines(port, token);
                    }
                }
                catch (Exception e)
                {
                    Report("Fehler an " + portName + ": " + e.Message + " (neuer Versuch ...)");
                    token.WaitHandle.WaitOne(2000);
                }
                finally
                {
                    lock (writeLock) activePort = null;
                    Connected = false;
                }
            }
            Report("Gestoppt");
        }

        private void ReadLines(SerialPort port, CancellationToken token)
        {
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

                Touch();
                for (int i = 0; i < n; i++)
                {
                    char ch = (char)buf[i];
                    if (ch == '\r' || ch == '\n')
                    {
                        if (sb.Length > 0)
                        {
                            Emit(sb.ToString());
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
}
