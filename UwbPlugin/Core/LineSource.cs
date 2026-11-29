using System;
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

    /// <summary>Common part of the line sources: background task, counters and events.</summary>
    public abstract class LineSource : ILineSource
    {
        private CancellationTokenSource cts;
        private long lineCount;
        private long lastDataTicks;
        private volatile bool connected;

        public event Action<string> LineReceived;
        public event Action<string> StatusChanged;

        public bool Connected
        {
            get => connected;
            protected set => connected = value;
        }

        public long LineCount => Interlocked.Read(ref lineCount);
        public DateTime LastDataUtc => new DateTime(Interlocked.Read(ref lastDataTicks), DateTimeKind.Utc);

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

        public virtual bool Send(string text) => false;

        public void Dispose() => Stop();

        /// <summary>Reads until the token is cancelled.</summary>
        protected abstract void Run(CancellationToken token);

        /// <summary>Marks that data arrived (also incomplete lines).</summary>
        protected void Touch() => Interlocked.Exchange(ref lastDataTicks, DateTime.UtcNow.Ticks);

        protected void Emit(string line)
        {
            Interlocked.Increment(ref lineCount);
            LineReceived?.Invoke(line);
        }

        protected void Report(string status) => StatusChanged?.Invoke(status);
    }
}
