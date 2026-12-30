using System;
using System.Diagnostics;
using System.IO.Ports;
using System.Text;
using System.Threading;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>The serial port of a module that is being configured (independent of the tracking connection).</summary>
    public sealed class SerialModuleLink : IModuleLink, IDisposable
    {
        private readonly string portName;
        private readonly int baud;
        private readonly bool dtr;
        private readonly StringBuilder buffer = new StringBuilder();
        private SerialPort port;

        public SerialModuleLink(string portName, int baud, bool dtr)
        {
            this.portName = portName;
            this.baud = baud;
            this.dtr = dtr;
            Open();
        }

        private void Open()
        {
            port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 100,
                WriteTimeout = 500,
                Encoding = Encoding.ASCII,
                DtrEnable = dtr,
                RtsEnable = false
            };
            port.Open();
            Thread.Sleep(500); // some boards restart when the port is opened
            port.DiscardInBuffer();
            buffer.Clear();
        }

        public void WriteLine(string line) => port.Write(line + "\r\n");

        public string ReadLine(int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                string text = buffer.ToString();
                int end = text.IndexOfAny(new[] { '\r', '\n' });
                if (end >= 0)
                {
                    buffer.Remove(0, end + 1);
                    if (end > 0)
                        return text.Substring(0, end);
                    continue;
                }

                if (buffer.Length > 4000)
                    buffer.Clear();
                if (port.BytesToRead > 0)
                    buffer.Append(port.ReadExisting());
                else if (sw.ElapsedMilliseconds >= timeoutMs)
                    return null;
                else
                    Thread.Sleep(10);
            }
        }

        public void Restarted()
        {
            port.Dispose();
            Thread.Sleep(2000);
            // a native USB port needs a moment to appear again
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Open();
                    return;
                }
                catch (Exception) when (attempt < 10)
                {
                    Thread.Sleep(500);
                }
            }
        }

        public void Dispose() => port?.Dispose();
    }
}
