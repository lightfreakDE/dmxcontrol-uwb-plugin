using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Device;
using Lumos.GUI.Net;
using org.dmxc.lumos.Kernel.DeviceProperties;
using org.dmxc.lumos.Kernel.PropertyType;
using Lumos.GUI.Net.gClient;
using LumosLIB.Kernel.Log;
using LumosProtobuf.Master;
using UwbPlugin.Core;

namespace UwbPlugin
{
    public sealed class HeadState
    {
        public Point3 Target { get; set; }
        public AimResult Aim { get; set; }
        public DateTime Time { get; set; }
    }

    public sealed class ActualPosition
    {
        public double Pan { get; set; }
        public double Tilt { get; set; }
        public DateTime Time { get; set; }
    }

    public sealed class DeviceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    public sealed class MasterInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// Owns config, serial/simulation source and tracker for the lifetime of the GUI.
    /// The window is only a view on this object.
    /// </summary>
    public sealed class UwbService
    {
        private static readonly ILumosLog log = LumosLogger.getInstance<UwbService>();
        private static readonly Lazy<UwbService> instance = new Lazy<UwbService>(() => new UwbService());
        public static UwbService Instance => instance.Value;

        private const double MIN_SEND_INTERVAL_S = 0.03; // max ~30 updates/s per tag
        private const double MIN_DELTA = 0.0002;

        private readonly UwbTracker tracker = new UwbTracker();
        private readonly ConcurrentDictionary<int, TagState> latest = new ConcurrentDictionary<int, TagState>();
        private readonly ConcurrentDictionary<int, TagState> targets = new ConcurrentDictionary<int, TagState>();
        private CancellationTokenSource loopCts;
        private readonly ConcurrentDictionary<int, SendState> sendStates = new ConcurrentDictionary<int, SendState>();
        private ILineSource source;
        private volatile UwbConfig snapshot;

        private sealed class SendState
        {
            public DateTime LastSent;
            public double Pan = -1, Tilt = -1;
            public int InFlight;
            public int OkCount;
        }

        private DateTime runStart = DateTime.UtcNow;

        /// <summary>Seconds without a range from an anchor after which it counts as silent.</summary>
        public const double AnchorTimeoutSeconds = 2.0;

        public UwbConfig Config { get; private set; }
        public bool Running { get; private set; }
        public string Status { get; private set; } = "Stopped";
        public IReadOnlyDictionary<int, TagState> Latest => latest;
        public ILineSource Source => source;

        /// <summary>
        /// true = anchor delivers ranges, false = anchor is silent (off, out of range, blocked), null = cannot judge
        /// (not running, or no data from the device at all, which is a connection problem and not an anchor problem).
        /// </summary>
        public bool? AnchorOk(int anchorId)
        {
            var src = source;
            if (!Running || src == null || !src.Connected || src.LineCount == 0)
                return null;
            var now = DateTime.UtcNow;
            if ((now - src.LastDataUtc).TotalSeconds > 3)
                return null;

            tracker.AnchorLastSeen.TryGetValue(anchorId, out DateTime seen);
            var since = seen > runStart ? seen : runStart;
            return (now - since).TotalSeconds <= AnchorTimeoutSeconds;
        }

        public bool SendCommand(string text) => source != null && source.Send(text);
        public UwbTracker Tracker => tracker;
        public bool SendToMasters { get; set; } = true;

        public event Action<string> StatusChanged;

        /// <summary>Drives the PositionMaster of every head with the calculated angles.</summary>
        public HeadMasterOutput HeadOutput { get; }

        private UwbService()
        {
            HeadOutput = new HeadMasterOutput(this);
            Config = UwbConfig.Load();
            Apply();
            tracker.TagUpdated += OnTagUpdated;
        }

        /// <summary>Hands a fresh snapshot of the (UI-edited) config to the tracker.</summary>
        public void Apply()
        {
            snapshot = Config.Clone();
            tracker.Configure(snapshot);
        }

        public void Save() => Config.Save();

        public void Start()
        {
            Stop();
            Apply();
            runStart = DateTime.UtcNow;
            tracker.ResetFilters();
            latest.Clear();
            targets.Clear();
            HeadStates.Clear();
            HeadOutput.Reset();
            sendStates.Clear();
            loopCts = new CancellationTokenSource();
            var loopToken = loopCts.Token;
            Task.Run(() => OutputLoop(loopToken), loopToken);

            source = Config.Simulation
                ? (ILineSource)new SimulatorLineSource(() => snapshot)
                : new SerialLineSource(Config.PortName, Config.BaudRate, Config.DtrEnable, Config.StartupCommand);
            source.LineReceived += tracker.ProcessLine;
            source.StatusChanged += SetStatus;
            Running = true;
            source.Start();
        }

        public void Stop()
        {
            loopCts?.Cancel();
            loopCts = null;
            if (source != null)
            {
                source.LineReceived -= tracker.ProcessLine;
                source.StatusChanged -= SetStatus;
                source.Dispose();
                source = null;
            }
            Running = false;
            SetStatus("Stopped");
        }

        private void SetStatus(string s)
        {
            Status = s;
            StatusChanged?.Invoke(s);
        }

        /// <summary>Tracker callback: stores the newest (dead-zone filtered) target. The output loop does the rest.</summary>
        private void OnTagUpdated(TagState s) => targets[s.TagId] = s;

        /// <summary>
        /// Runs at a fixed ~40 Hz independent of the measurement rate: eases every tag's output towards its target
        /// (so it keeps decelerating between two measurements), maps it to Pan/Tilt and sends it to the master.
        /// </summary>
        private void OutputLoop(CancellationToken token)
        {
            var smoothers = new Dictionary<int, TagSmoother>();
            var sw = Stopwatch.StartNew();
            double prev = sw.Elapsed.TotalSeconds;

            while (!token.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = now - prev;
                prev = now;
                var cfg = snapshot;

                foreach (var kv in targets)
                {
                    var t = kv.Value;
                    if (!smoothers.TryGetValue(kv.Key, out TagSmoother sm))
                        smoothers[kv.Key] = sm = new TagSmoother();

                    if ((DateTime.UtcNow - t.Timestamp).TotalSeconds > 1.5)
                    {
                        sm.Reset(); // tag lost: stop sending, jump to the new position when it returns
                        continue;
                    }

                    Point3 p = sm.Step(t.Filtered, dt, cfg.SmoothingTime);
                    UwbTracker.Map(cfg, p, out double pan, out double tilt);
                    var output = new TagState
                    {
                        TagId = t.TagId,
                        Raw = t.Raw,
                        Filtered = p,
                        RmsError = t.RmsError,
                        AnchorsUsed = t.AnchorsUsed,
                        Pan = pan,
                        Tilt = tilt,
                        Timestamp = t.Timestamp
                    };
                    latest[kv.Key] = output;
                    UpdateHeads(cfg, output);
                    Publish(output, DateTime.UtcNow);
                }

                token.WaitHandle.WaitOne(25);
            }
        }

        /// <summary>Per head name: the angles that point it at its tag (updated about 40 times per second).</summary>
        public ConcurrentDictionary<string, HeadState> HeadStates { get; } = new ConcurrentDictionary<string, HeadState>();

        private void UpdateHeads(UwbConfig cfg, TagState tag)
        {
            foreach (var h in cfg.Heads)
            {
                if (!h.Enabled || h.TagId != tag.TagId)
                    continue;

                var target = new Point3(tag.Filtered.X, tag.Filtered.Y, cfg.Is3D ? tag.Filtered.Z : cfg.AimHeight);
                HeadStates.TryGetValue(h.Name, out HeadState old);
                var aim = Aiming.Aim(h, target, old != null && old.Aim.Ok ? old.Aim.Pan : (double?)null);
                HeadStates[h.Name] = new HeadState { Target = target, Aim = aim, Time = DateTime.UtcNow };

                if (SendToMasters)
                    HeadOutput.Publish(h, aim, DateTime.UtcNow);
                else
                    HeadOutput.Status[h.Name] = "Senden an Master ist ausgeschaltet (Tab Einrichtung)";
            }
        }

        private void Publish(TagState s, DateTime now)
        {
            if (!SendToMasters)
            {
                SendInfo[s.TagId] = "Senden ist ausgeschaltet";
                return;
            }

            var tag = snapshot.Tags.FirstOrDefault(t => t.TagId == s.TagId);
            if (tag == null || !tag.Enabled)
            {
                SendInfo[s.TagId] = "Tag nicht aktiv";
                return;
            }
            if (string.IsNullOrEmpty(tag.MasterId))
            {
                SendInfo[s.TagId] = "Kein Master gewählt";
                return;
            }

            var st = sendStates.GetOrAdd(s.TagId, _ => new SendState());
            if ((now - st.LastSent).TotalSeconds < MIN_SEND_INTERVAL_S)
                return;
            if (Math.Abs(s.Pan - st.Pan) < MIN_DELTA && Math.Abs(s.Tilt - st.Tilt) < MIN_DELTA)
                return; // settled: nothing to send
            if (System.Threading.Interlocked.CompareExchange(ref st.InFlight, 1, 0) != 0)
                return; // previous request still running, drop this sample

            st.LastSent = now;
            st.Pan = s.Pan;
            st.Tilt = s.Tilt;
            _ = SendAsync(s.TagId, tag.MasterId, s.Pan, s.Tilt, st);
        }

        /// <summary>Per tag: what happened on the last attempt to drive the PositionMaster (shown in the UI).</summary>
        public ConcurrentDictionary<int, string> SendInfo { get; } = new ConcurrentDictionary<int, string>();

        private async Task SendAsync(int tagId, string masterId, double pan, double tilt, SendState st)
        {
            try
            {
                var client = GrpcManager.getInstance().LookupService<Master_gClient>();
                if (client == null)
                {
                    SendInfo[tagId] = "Fehler: Master-Dienst der GUI nicht verfügbar";
                    return;
                }

                bool okPan = await client.SetMasterValueAsync(Fader(masterId, "Pan", pan)).ConfigureAwait(false);
                bool okTilt = await client.SetMasterValueAsync(Fader(masterId, "Tilt", tilt)).ConfigureAwait(false);
                if (okPan && okTilt)
                {
                    st.OkCount++;
                    SendInfo[tagId] = string.Format(CultureInfo.CurrentCulture, "OK ({0}x), zuletzt {1:0.00}/{2:0.00}", st.OkCount, pan, tilt);
                }
                else
                {
                    // allow an immediate retry with the same values
                    st.Pan = st.Tilt = -1;
                    SendInfo[tagId] = "Kernel hat den Wert nicht übernommen (Master nicht gefunden oder keine Verbindung zum Kernel)";
                }
            }
            catch (Exception e)
            {
                st.Pan = st.Tilt = -1;
                SendInfo[tagId] = "Fehler: " + e.Message;
            }
            finally
            {
                st.InFlight = 0;
            }
        }

        internal static SetMasterValueRequest Fader(string masterId, string name, double value01) =>
            new SetMasterValueRequest
            {
                MasterId = masterId,
                Fader = new MasterFaderDescriptor { MasterId = masterId, Name = name, Absolut = value01 }
            };

        #region Real device position (read from DMXControl)

        /// <summary>Per head name: the pan/tilt the device really outputs right now (degrees as DMXControl shows them).</summary>
        public ConcurrentDictionary<string, ActualPosition> HeadActual { get; } = new ConcurrentDictionary<string, ActualPosition>();

        private int pollConsumers;
        private CancellationTokenSource pollCts;
        private readonly object pollLock = new object();

        /// <summary>Views that show the real head positions call this while they are visible; polling runs only then.</summary>
        public void AcquirePolling()
        {
            lock (pollLock)
            {
                if (++pollConsumers != 1) return;
                pollCts = new CancellationTokenSource();
                var token = pollCts.Token;
                Task.Run(() => PollLoop(token), token);
            }
        }

        public void ReleasePolling()
        {
            lock (pollLock)
            {
                if (pollConsumers > 0 && --pollConsumers == 0)
                {
                    pollCts?.Cancel();
                    pollCts = null;
                }
            }
        }

        private async Task PollLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    foreach (var h in Config.Heads.ToList())
                    {
                        if (!h.Enabled || string.IsNullOrEmpty(h.DeviceId)) continue;
                        var pos = await ReadActualPositionAsync(h.DeviceId).ConfigureAwait(false);
                        if (pos != null)
                            HeadActual[h.Name] = new ActualPosition { Pan = pos.Pan, Tilt = pos.Tilt, Time = DateTime.UtcNow };
                    }
                }
                catch (Exception e)
                {
                    log.Debug("UWB: reading head positions failed: {0}", e.Message);
                }
                token.WaitHandle.WaitOne(150);
            }
        }

        /// <summary>Current output pan/tilt of a device, or null when unavailable (not connected, no position property).</summary>
        public static async Task<Position> ReadActualPositionAsync(string deviceId)
        {
            var dev = await DeviceManager.getInstance().GetDeviceByID(deviceId).ConfigureAwait(false);
            var prop = dev?.GUIProperties.FirstOrDefault(p => p.PropertyType == EPropertyType.Position);
            if (prop == null) return null;
            return await prop.CurrentOutputValue().ConfigureAwait(false) as Position;
        }

        /// <summary>Devices of the project that have a position property (moving heads).</summary>
        public static List<DeviceInfo> GetPositionDevices()
        {
            try
            {
                return DeviceManager.getInstance().Devices
                    .Where(d => d.GUIProperties.Any(p => p.PropertyType == EPropertyType.Position))
                    .OrderBy(d => d.Number)
                    .Select(d => new DeviceInfo { Id = d.ID, Name = d.Number + " - " + d.Name })
                    .ToList();
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to list devices: {0}", e.Message);
                return new List<DeviceInfo>();
            }
        }

        #endregion

        public async Task<List<MasterInfo>> GetPositionMastersAsync()
        {
            try
            {
                var client = GrpcManager.getInstance().LookupService<Master_gClient>();
                if (client == null)
                {
                    log.Warn("UWB: Master_gClient not available");
                    return new List<MasterInfo>();
                }

                var all = (await client.GetMastersAsync().ConfigureAwait(false)).ToList();
                var result = all.Where(m => m.Type == EMasterType.Position)
                                .OrderBy(m => m.Number)
                                .Select(m => new MasterInfo { Id = m.MasterId, Name = m.Number + " - " + (string.IsNullOrEmpty(m.DisplayName) ? m.Name : m.DisplayName) })
                                .ToList();
                log.Info("UWB: kernel reported {0} masters, {1} of them position masters", all.Count, result.Count);
                return result;
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to load masters: {0}", e.Message);
                return new List<MasterInfo>();
            }
        }
    }
}
