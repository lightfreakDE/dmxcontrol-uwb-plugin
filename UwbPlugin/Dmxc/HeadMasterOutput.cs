using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Device;
using Lumos.GUI.Facade.Master;
using Lumos.GUI.Net;
using Lumos.GUI.Net.gClient;
using LumosLIB.Kernel.Log;
using LumosLIB.Tools.gRPC;
using LumosProtobuf.Master;
using org.dmxc.lumos.GUI.Master;
using org.dmxc.lumos.Kernel.DeviceProperties;
using org.dmxc.lumos.Kernel.Master;
using org.dmxc.lumos.Kernel.PropertyType;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// Drives one PositionMaster per moving head with the calculated pan/tilt angles. The masters are created
    /// automatically ("UWB &lt;head name&gt;") and their Min/Max are set to the head's pan/tilt range, so the
    /// user only has to apply each master to its head in DMXControl.
    /// </summary>
    public sealed class HeadMasterOutput
    {
        /// <summary>Display name prefix of the masters the plugin creates; their range is kept in line with the head.</summary>
        public const string NAME_PREFIX = "UWB ";

        private const double REFRESH_SECONDS = 5;
        private const double MIN_SEND_INTERVAL_S = 0.03;
        private const double MIN_DELTA = 0.00005; // about 0.03 degrees at a 540 degree pan range

        private static readonly ILumosLog log = LumosLogger.getInstance<HeadMasterOutput>();

        private sealed class Binding
        {
            public volatile string MasterId;
            public string ConfiguredId;
            public double PanMin, PanMax, TiltMin, TiltMax;
            public DateTime Checked;
            public int Ensuring;
            public DateTime LastSent;
            public double Pan = -1, Tilt = -1;
            public int InFlight;
        }

        private readonly UwbService svc;
        private readonly ConcurrentDictionary<string, Binding> bindings = new ConcurrentDictionary<string, Binding>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);

        /// <summary>Per head name: what is happening with its master (shown in the UI).</summary>
        public ConcurrentDictionary<string, string> Status { get; } = new ConcurrentDictionary<string, string>();

        /// <summary>A master was created or assigned to a head (raised on a background thread).</summary>
        public event Action MastersChanged;

        internal HeadMasterOutput(UwbService svc)
        {
            this.svc = svc;
        }

        public void Reset()
        {
            bindings.Clear();
            Status.Clear();
        }

        /// <summary>Called from the output loop for every head that follows a tag.</summary>
        public void Publish(HeadConfig head, AimResult aim, DateTime now)
        {
            if (!head.DriveMaster)
            {
                Status[head.Name] = "Ausgabe für diese Lampe ist ausgeschaltet";
                return;
            }

            var b = bindings.GetOrAdd(head.Name, _ => new Binding());
            bool stale = (now - b.Checked).TotalSeconds > REFRESH_SECONDS
                         || (b.MasterId != null && head.MasterId != b.ConfiguredId);
            if (stale && b.Ensuring == 0)
                _ = EnsureAsync(head.Name);

            string id = b.MasterId;
            if (id == null)
                return;

            if (!aim.Ok)
            {
                Status[head.Name] = aim.Reason + " - letzter Wert bleibt stehen";
                return;
            }

            bool panOk = MasterRange.ToFader(aim.Pan, b.PanMin, b.PanMax, out double pan);
            bool tiltOk = MasterRange.ToFader(aim.Tilt, b.TiltMin, b.TiltMax, out double tilt);

            if ((now - b.LastSent).TotalSeconds < MIN_SEND_INTERVAL_S)
                return;
            if (Math.Abs(pan - b.Pan) < MIN_DELTA && Math.Abs(tilt - b.Tilt) < MIN_DELTA)
                return; // settled
            if (Interlocked.CompareExchange(ref b.InFlight, 1, 0) != 0)
                return;

            b.LastSent = now;
            b.Pan = pan;
            b.Tilt = tilt;

            string text = panOk && tiltOk
                ? string.Format(CultureInfo.CurrentCulture, "Sendet Pan {0:0.0}°  Tilt {1:0.0}°", aim.Pan, aim.Tilt)
                : string.Format(CultureInfo.CurrentCulture, "Pan {0:0.0}° / Tilt {1:0.0}° liegt außerhalb von Min/Max des Masters und wird begrenzt", aim.Pan, aim.Tilt);
            _ = SendAsync(head.Name, id, pan, tilt, b, text);
        }

        private async Task SendAsync(string headName, string masterId, double pan, double tilt, Binding b, string okText)
        {
            try
            {
                bool okPan = await DmxcTools.SetMasterFaderAsync(masterId, "Pan", pan).ConfigureAwait(false);
                bool okTilt = await DmxcTools.SetMasterFaderAsync(masterId, "Tilt", tilt).ConfigureAwait(false);
                if (okPan && okTilt)
                {
                    Status[headName] = okText;
                }
                else
                {
                    b.Pan = b.Tilt = -1;
                    b.Checked = DateTime.MinValue; // master gone or kernel not reachable: check again
                    Status[headName] = "Kernel hat den Wert nicht übernommen";
                }
            }
            catch (Exception e)
            {
                b.Pan = b.Tilt = -1;
                Status[headName] = "Fehler: " + e.Message;
            }
            finally
            {
                b.InFlight = 0;
            }
        }

        /// <summary>Creates / finds the master of every enabled head and aligns its range.</summary>
        public async Task EnsureAllAsync()
        {
            foreach (var h in svc.Config.Heads.ToList())
                if (h.Enabled && h.DriveMaster)
                    await EnsureAsync(h.Name, adopt: true).ConfigureAwait(false);
        }

        private async Task EnsureAsync(string headName, bool adopt = false)
        {
            var b = bindings.GetOrAdd(headName, _ => new Binding());
            if (Interlocked.CompareExchange(ref b.Ensuring, 1, 0) != 0)
                return;

            // one at a time, so a master is never created twice
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var head = svc.Config.Heads.ToList().FirstOrDefault(h => h.Name == headName);
                if (head == null)
                    return;

                if (!DmxcTools.ProjectReady)
                {
                    Status[headName] = "Warte auf DMXControl (noch keine Master geladen)";
                    return;
                }

                var masters = MasterManager.getInstance();
                string wantedName = NAME_PREFIX + head.Name;
                // the kernel names every new master "PositionMaster n" (read only); the plugin labels it with the display name
                var master = await masters.GetPositionMasterByID(head.MasterId).ConfigureAwait(false)
                             ?? masters.PositionMasters.FirstOrDefault(m => m.DisplayName == wantedName);

                bool unlabeled = master != null && (string.IsNullOrEmpty(master.DisplayName) || master.DisplayName == master.Name);
                bool labeledByPlugin = master?.DisplayName != null && master.DisplayName.StartsWith(NAME_PREFIX, StringComparison.Ordinal);
                // adopt: the user pressed the button, so a still unlabeled master assigned to this head is taken over
                bool owned = master != null && (master.ID == head.OwnedMasterId || labeledByPlugin || (adopt && unlabeled));
                bool setLabel = owned && master.DisplayName != wantedName && (unlabeled || labeledByPlugin);

                if (master == null)
                {
                    if (!svc.Config.AutoCreateHeadMasters)
                    {
                        b.MasterId = null;
                        Status[headName] = "Kein Position-Master gewählt (automatisches Anlegen ist aus)";
                        return;
                    }

                    var client = GrpcManager.getInstance().LookupService<Master_gClient>();
                    string newId = await client.CreateMasterAsync(EMasterType.Position, wantedName).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(newId))
                    {
                        Status[headName] = "Position-Master konnte nicht angelegt werden";
                        return;
                    }
                    owned = true;
                    setLabel = true;
                    head.OwnedMasterId = newId;
                    log.Info("UWB: created position master for head '{0}'", head.Name);

                    master = await DmxcTools.WaitForFacadeAsync(() => masters.GetPositionMasterByID(newId)).ConfigureAwait(false);
                    if (master == null)
                    {
                        // remember it, so that the next attempt does not create another one
                        head.MasterId = newId;
                        Status[headName] = "Position-Master ist noch nicht verfügbar";
                        return;
                    }
                }

                // take over the range of the real device, if one is linked
                await ReadDeviceRangeAsync(head).ConfigureAwait(false);

                bool labelFailed = false;
                if (owned)
                {
                    head.OwnedMasterId = master.ID;
                    if (setLabel)
                    {
                        labelFailed = !await master.setParameterAsync(MasterParameters.PARA_DISPLAY_NAME, wantedName).ConfigureAwait(false);
                        if (labelFailed)
                            log.Warn("UWB: unable to set the display name '{0}' on a position master", wantedName);
                    }
                    await SetIfDifferentAsync(master, MasterParameters.PARA_MIN, head.PanMin, head.TiltMin).ConfigureAwait(false);
                    await SetIfDifferentAsync(master, MasterParameters.PARA_MAX, head.PanMax, head.TiltMax).ConfigureAwait(false);
                }

                var min = await GetPositionAsync(master, MasterParameters.PARA_MIN).ConfigureAwait(false);
                var max = await GetPositionAsync(master, MasterParameters.PARA_MAX).ConfigureAwait(false);
                if (min == null || max == null)
                {
                    Status[headName] = "Min/Max des Position-Masters nicht lesbar";
                    return;
                }

                b.PanMin = min.Pan;
                b.PanMax = max.Pan;
                b.TiltMin = min.Tilt;
                b.TiltMax = max.Tilt;

                string id = master.ID;
                bool assigned = head.MasterId != id;
                head.MasterId = id;
                b.ConfiguredId = id;
                if (b.MasterId != id)
                {
                    b.Pan = b.Tilt = -1;
                    b.MasterId = id;
                    Status[headName] = string.Format(CultureInfo.CurrentCulture,
                        "Master bereit (Pan {0:0} bis {1:0}, Tilt {2:0} bis {3:0})", b.PanMin, b.PanMax, b.TiltMin, b.TiltMax);
                }
                if (labelFailed)
                    Status[headName] = "Der Anzeigename \"" + wantedName + "\" konnte nicht gesetzt werden (siehe LumosGUI.log)";

                if (assigned || setLabel)
                {
                    svc.SaveAssignment();
                    MastersChanged?.Invoke();
                }
            }
            catch (Exception e)
            {
                Status[headName] = "Fehler: " + e.Message;
                log.Warn("UWB: preparing the master of head {0} failed: {1}", headName, e.Message);
            }
            finally
            {
                b.Checked = DateTime.UtcNow;
                b.Ensuring = 0;
                gate.Release();
            }
        }

        private static async Task<Position> GetPositionAsync(IMasterFacade master, string parameter) =>
            await master.getParameterAsync(parameter).ConfigureAwait(false) as Position;

        private static async Task SetIfDifferentAsync(IMasterFacade master, string parameter, double pan, double tilt)
        {
            var current = await GetPositionAsync(master, parameter).ConfigureAwait(false);
            if (current != null && Math.Abs(current.Pan - pan) < 0.01 && Math.Abs(current.Tilt - tilt) < 0.01)
                return;
            await master.setParameterAsync(parameter, new Position(pan, tilt)).ConfigureAwait(false);
        }

        private static Task ReadDeviceRangeAsync(HeadConfig head)
        {
            if (string.IsNullOrEmpty(head.DeviceId))
                return Task.CompletedTask;

            return Task.Run(async () =>
            {
                try
                {
                    var dev = await DeviceManager.getInstance().GetDeviceByID(head.DeviceId).ConfigureAwait(false);
                    var prop = dev?.GUIProperties.FirstOrDefault(p => p.PropertyType == EPropertyType.Position);
                    var type = prop?.TypeDescriptor();
                    var lo = type?.LowerBound?.FromPropertyValue() as Position;
                    var hi = type?.UpperBound?.FromPropertyValue() as Position;
                    // ignore normalised ranges such as -1..1: only degree ranges are useful here
                    if (lo == null || hi == null || hi.Pan - lo.Pan < 10 || hi.Tilt - lo.Tilt < 10)
                        return;

                    head.PanMin = lo.Pan;
                    head.PanMax = hi.Pan;
                    head.TiltMin = lo.Tilt;
                    head.TiltMax = hi.Tilt;
                }
                catch (Exception e)
                {
                    log.Debug("UWB: unable to read the pan/tilt range of a device: {0}", e.Message);
                }
            });
        }
    }
}
