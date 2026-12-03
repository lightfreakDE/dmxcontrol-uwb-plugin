using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using LumosLIB.Kernel.Log;
using UwbPlugin.Core;

namespace UwbPlugin
{
    public sealed class HeadState
    {
        public Point3 Target { get; set; }
        public AimResult Aim { get; set; }

        /// <summary>Distance from the head to the aim point in meters.</summary>
        public double Distance { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>
    /// Owns config, serial/simulation source and tracker for the lifetime of the GUI.
    /// The windows are only views on this object.
    /// </summary>
    public sealed class UwbService
    {
        private static readonly ILumosLog log = LumosLogger.getInstance<UwbService>();
        private static readonly Lazy<UwbService> instance = new Lazy<UwbService>(() => new UwbService());
        public static UwbService Instance => instance.Value;

        private readonly ConcurrentDictionary<int, TagState> latest = new ConcurrentDictionary<int, TagState>();
        private readonly ConcurrentDictionary<int, TagState> targets = new ConcurrentDictionary<int, TagState>();
        private readonly object saveLock = new object();
        private CancellationTokenSource loopCts;
        private volatile UwbConfig snapshot;
        private DateTime runStart = DateTime.UtcNow;

        /// <summary>Seconds without a range from an anchor after which it counts as silent.</summary>
        public const double AnchorTimeoutSeconds = 2.0;

        /// <summary>Seconds without any data after which the connection counts as stalled.</summary>
        public const double ConnectionTimeoutSeconds = 3.0;

        /// <summary>The live configuration the windows edit; call <see cref="Apply"/> after changes.</summary>
        public UwbConfig Config { get; }

        public bool Running { get; private set; }
        public string Status { get; private set; } = "Gestoppt";
        public UwbTracker Tracker { get; } = new UwbTracker();
        public ILineSource Source { get; private set; }

        /// <summary>Per tag: the smoothed position and aim point of the output loop.</summary>
        public IReadOnlyDictionary<int, TagState> Latest => latest;

        /// <summary>Per head name: the angles that point it at its tag (updated about 40 times per second).</summary>
        public ConcurrentDictionary<string, HeadState> HeadStates { get; } = new ConcurrentDictionary<string, HeadState>();

        /// <summary>Master switch for sending angles to the masters (not saved).</summary>
        public bool SendToMasters { get; set; } = true;

        /// <summary>Live corrections per tag (set from DMXControl executors, runtime values).</summary>
        public TagOffsetStore Offsets { get; } = new TagOffsetStore();

        /// <summary>The macros DMXControl uses to set the offsets.</summary>
        public TagOffsetMacros OffsetMacros { get; }

        /// <summary>Drives the PositionMaster of every head with the calculated angles.</summary>
        public HeadMasterOutput HeadOutput { get; }

        /// <summary>Drives the ParameterMaster of every head that zooms with the distance.</summary>
        public HeadZoomOutput ZoomOutput { get; }

        /// <summary>Inputs of the Input Assignment that choose the tag of each head.</summary>
        public HeadTagInput TagInput { get; }

        /// <summary>The real pan/tilt of the devices linked to the heads.</summary>
        public DevicePositions Devices { get; }

        public event Action<string> StatusChanged;

        private UwbService()
        {
            Config = UwbConfig.Load();
            HeadOutput = new HeadMasterOutput(this);
            ZoomOutput = new HeadZoomOutput(this);
            TagInput = new HeadTagInput(this);
            OffsetMacros = new TagOffsetMacros(this, Offsets);
            Devices = new DevicePositions(() => Config);
            Apply();
            Tracker.TagUpdated += OnTagUpdated;
        }

        /// <summary>Hands a fresh snapshot of the (UI-edited) config to the tracker.</summary>
        public void Apply()
        {
            snapshot = Config.Clone();
            Tracker.Configure(snapshot);
        }

        public void Save()
        {
            lock (saveLock)
                Config.Save();
        }

        /// <summary>Keeps a master or macro assignment that was made in the background.</summary>
        internal void SaveAssignment()
        {
            try
            {
                Apply();
                Save();
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to save the assignment: {0}", e.Message);
            }
        }

        /// <summary>
        /// true = anchor delivers ranges, false = anchor is silent (off, out of range, blocked), null = cannot judge
        /// (not running, or no data from the device at all, which is a connection problem and not an anchor problem).
        /// </summary>
        public bool? AnchorOk(int anchorId)
        {
            var src = Source;
            if (!Running || src == null || !src.Connected || src.LineCount == 0)
                return null;
            var now = DateTime.UtcNow;
            if ((now - src.LastDataUtc).TotalSeconds > ConnectionTimeoutSeconds)
                return null;

            Tracker.AnchorLastSeen.TryGetValue(anchorId, out DateTime seen);
            var since = seen > runStart ? seen : runStart;
            return (now - since).TotalSeconds <= AnchorTimeoutSeconds;
        }

        public bool SendCommand(string text) => Source != null && Source.Send(text);

        public void Start()
        {
            Stop();
            Apply();
            runStart = DateTime.UtcNow;
            Tracker.ResetFilters();
            latest.Clear();
            targets.Clear();
            HeadStates.Clear();
            HeadOutput.Reset();
            ZoomOutput.Reset();
            loopCts = new CancellationTokenSource();
            var loopToken = loopCts.Token;
            Task.Run(() => OutputLoop(loopToken), loopToken);

            Source = Config.Simulation
                ? (ILineSource)new SimulatorLineSource(() => snapshot)
                : new SerialLineSource(Config.PortName, Config.BaudRate, Config.DtrEnable, Config.StartupCommand);
            Source.LineReceived += Tracker.ProcessLine;
            Source.StatusChanged += SetStatus;
            Running = true;
            Source.Start();
        }

        public void Stop()
        {
            loopCts?.Cancel();
            loopCts = null;
            var source = Source;
            if (source != null)
            {
                source.LineReceived -= Tracker.ProcessLine;
                source.StatusChanged -= SetStatus;
                source.Dispose();
                Source = null;
            }
            Running = false;
            SetStatus("Gestoppt");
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
        /// (so it keeps decelerating between two measurements) and calculates the angles of the heads that follow it.
        /// </summary>
        private void OutputLoop(CancellationToken token)
        {
            var motions = new Dictionary<int, TagMotion>();
            var sw = Stopwatch.StartNew();
            double prev = sw.Elapsed.TotalSeconds;

            while (!token.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = now - prev;
                prev = now;
                var cfg = snapshot;
                OffsetMacros.Update();
                TagInput.Sync(cfg);

                foreach (var kv in targets)
                {
                    if (!motions.TryGetValue(kv.Key, out TagMotion motion))
                        motions[kv.Key] = motion = new TagMotion();

                    var output = motion.Step(kv.Value, Offsets.Get(kv.Key), cfg, dt, DateTime.UtcNow);
                    if (output == null)
                        continue;
                    latest[kv.Key] = output;
                    UpdateHeads(cfg, output);
                }

                token.WaitHandle.WaitOne(25);
            }
        }

        private void UpdateHeads(UwbConfig cfg, TagState tag)
        {
            foreach (var h in cfg.Heads)
            {
                if (!h.Enabled || TagInput.EffectiveTag(h) != tag.TagId)
                    continue;

                var target = tag.AimPoint(cfg);
                HeadStates.TryGetValue(h.Name, out HeadState old);
                var aim = Aiming.Aim(h, target, old != null && old.Aim.Ok ? old.Aim.Pan : (double?)null);
                double distance = new Point3(h.X, h.Y, h.Z).DistanceTo(target);
                HeadStates[h.Name] = new HeadState { Target = target, Aim = aim, Distance = distance, Time = DateTime.UtcNow };

                if (SendToMasters)
                {
                    HeadOutput.Publish(h, aim, DateTime.UtcNow);
                    ZoomOutput.Publish(h, distance, DateTime.UtcNow);
                }
                else
                {
                    HeadOutput.Status[h.Name] = "Senden ist ausgeschaltet (Haken \"Winkel an die Lampen-Master senden\")";
                    ZoomOutput.Status[h.Name] = "Senden ist ausgeschaltet";
                }
            }
        }
    }
}
