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

        private readonly UwbTracker tracker = new UwbTracker();
        private readonly ConcurrentDictionary<int, TagState> latest = new ConcurrentDictionary<int, TagState>();
        private readonly ConcurrentDictionary<int, TagState> targets = new ConcurrentDictionary<int, TagState>();
        private CancellationTokenSource loopCts;
        private ILineSource source;
        private volatile UwbConfig snapshot;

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

        /// <summary>Live corrections per tag (set from DMXControl executors, runtime values).</summary>
        public TagOffsetStore Offsets { get; } = new TagOffsetStore();

        /// <summary>The macros DMXControl uses to set the offsets.</summary>
        public TagOffsetMacros OffsetMacros { get; }

        /// <summary>Drives the PositionMaster of every head with the calculated angles.</summary>
        public HeadMasterOutput HeadOutput { get; }

        private UwbService()
        {
            HeadOutput = new HeadMasterOutput(this);
            OffsetMacros = new TagOffsetMacros(this, Offsets);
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
        /// (so it keeps decelerating between two measurements), calculates the angles of the heads that follow it.
        /// </summary>
        private void OutputLoop(CancellationToken token)
        {
            var smoothers = new Dictionary<int, TagSmoother>();
            var offsetSmoothers = new Dictionary<int, TagSmoother>();
            var sw = Stopwatch.StartNew();
            double prev = sw.Elapsed.TotalSeconds;

            while (!token.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = now - prev;
                prev = now;
                var cfg = snapshot;
                OffsetMacros.Update();

                foreach (var kv in targets)
                {
                    var t = kv.Value;
                    if (!smoothers.TryGetValue(kv.Key, out TagSmoother sm))
                        smoothers[kv.Key] = sm = new TagSmoother();
                    if (!offsetSmoothers.TryGetValue(kv.Key, out TagSmoother osm))
                        offsetSmoothers[kv.Key] = osm = new TagSmoother();

                    if ((DateTime.UtcNow - t.Timestamp).TotalSeconds > 1.5)
                    {
                        sm.Reset(); // tag lost: stop sending, jump to the new position when it returns
                        continue;
                    }

                    TagOffset offset = Offsets.Get(kv.Key);
                    double followTime = offset.FollowTime(cfg.SmoothingTime);
                    Point3 p = sm.Step(t.Filtered, dt, followTime);
                    // fader moves arrive in steps: ease the offsets in as well
                    Point3 shift = osm.Step(new Point3(offset.X, offset.Y, offset.Z), dt, Math.Max(followTime, 0.15));
                    // outside the room the lights stay at its edge (in hold mode the tracker delivers no outside positions)
                    var aim = new TagOffset { X = shift.X, Y = shift.Y }.Apply(UwbTracker.ClampToRoom(cfg, p));
                    var output = new TagState
                    {
                        TagId = t.TagId,
                        Raw = t.Raw,
                        Filtered = p,
                        RmsError = t.RmsError,
                        AnchorsUsed = t.AnchorsUsed,
                        Timestamp = t.Timestamp,
                        Aim = aim,
                        HeightOffset = shift.Z
                    };
                    latest[kv.Key] = output;
                    UpdateHeads(cfg, output);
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

                var target = new Point3(tag.Aim.X, tag.Aim.Y, (cfg.Is3D ? tag.Filtered.Z : cfg.AimHeight) + tag.HeightOffset);
                HeadStates.TryGetValue(h.Name, out HeadState old);
                var aim = Aiming.Aim(h, target, old != null && old.Aim.Ok ? old.Aim.Pan : (double?)null);
                HeadStates[h.Name] = new HeadState { Target = target, Aim = aim, Time = DateTime.UtcNow };

                if (SendToMasters)
                    HeadOutput.Publish(h, aim, DateTime.UtcNow);
                else
                    HeadOutput.Status[h.Name] = "Senden ist ausgeschaltet (Haken \"Winkel an die Lampen-Master senden\")";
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
