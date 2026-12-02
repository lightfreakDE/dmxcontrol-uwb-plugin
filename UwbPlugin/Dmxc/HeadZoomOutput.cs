using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Facade.Master;
using Lumos.GUI.Net;
using Lumos.GUI.Net.gClient;
using LumosLIB.Kernel.Log;
using LumosProtobuf.Master;
using org.dmxc.lumos.GUI.Master;
using org.dmxc.lumos.Kernel.Master;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// Drives one ParameterMaster per moving head with the zoom that keeps the light spot at the wanted size: the farther
    /// the aim point, the narrower the beam. The masters are created automatically ("UWB Zoom &lt;head name&gt;"), their
    /// Min/Max are the zoom range of the lamp, and the user applies each master to the zoom of its lamp in DMXControl.
    /// </summary>
    public sealed class HeadZoomOutput
    {
        /// <summary>Display name prefix of the masters the plugin creates; their range is kept in line with the lamp.</summary>
        public const string NAME_PREFIX = "UWB Zoom ";

        /// <summary>The fader of a ParameterMaster.</summary>
        private const string FADER = "Master";

        private const double REFRESH_SECONDS = 5;
        private const double MIN_SEND_INTERVAL_S = 0.1;
        private const double MIN_DELTA = 0.002;

        private static readonly ILumosLog log = LumosLogger.getInstance<HeadZoomOutput>();

        private sealed class Binding
        {
            public volatile string MasterId;
            public string ConfiguredId;
            public double Min, Max;
            public DateTime Checked;
            public int Ensuring;
            public DateTime LastSent;
            public double Fader = -1;
            public int InFlight;
        }

        private readonly UwbService svc;
        private readonly ConcurrentDictionary<string, Binding> bindings = new ConcurrentDictionary<string, Binding>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);

        /// <summary>Per head name: what is happening with its zoom master (shown in the UI).</summary>
        public ConcurrentDictionary<string, string> Status { get; } = new ConcurrentDictionary<string, string>();

        /// <summary>A master was created or assigned to a head (raised on a background thread).</summary>
        public event Action MastersChanged;

        internal HeadZoomOutput(UwbService svc)
        {
            this.svc = svc;
        }

        public void Reset()
        {
            bindings.Clear();
            Status.Clear();
        }

        /// <summary>Called from the output loop for every head that follows a tag.</summary>
        public void Publish(HeadConfig head, double distance, DateTime now)
        {
            if (!head.ZoomEnabled)
            {
                Status[head.Name] = "Zoom folgt der Entfernung: aus";
                return;
            }

            var b = bindings.GetOrAdd(head.Name, _ => new Binding());
            bool stale = (now - b.Checked).TotalSeconds > REFRESH_SECONDS
                         || (b.MasterId != null && head.ZoomMasterId != b.ConfiguredId);
            if (stale && b.Ensuring == 0)
                _ = EnsureAsync(head.Name);

            string id = b.MasterId;
            if (id == null)
                return;

            double angle = SpotZoom.Zoom(head, distance, out bool limited);
            MasterRange.ToFader(angle, b.Min, b.Max, out double fader);

            string text = string.Format(CultureInfo.CurrentCulture, "Zoom {0:0.0}° bei {1:0.0} m Entfernung (Lichtfleck {2:0.0} m)",
                angle, distance, SpotZoom.SpotDiameter(distance, angle));
            if (limited)
                text += string.Format(CultureInfo.CurrentCulture, ": der Zoombereich {0:0} bis {1:0}° der Lampe erlaubt nicht {2:0.0} m", head.ZoomMin, head.ZoomMax, head.SpotDiameter);
            Status[head.Name] = text;

            if ((now - b.LastSent).TotalSeconds < MIN_SEND_INTERVAL_S)
                return;
            if (Math.Abs(fader - b.Fader) < MIN_DELTA)
                return; // settled
            if (Interlocked.CompareExchange(ref b.InFlight, 1, 0) != 0)
                return;

            b.LastSent = now;
            b.Fader = fader;
            _ = SendAsync(head.Name, id, fader, b);
        }

        private async Task SendAsync(string headName, string masterId, double fader, Binding b)
        {
            try
            {
                if (!await DmxcTools.SetMasterFaderAsync(masterId, FADER, fader).ConfigureAwait(false))
                {
                    b.Fader = -1;
                    b.Checked = DateTime.MinValue; // master gone or kernel not reachable: check again
                    Status[headName] = "Kernel hat den Zoom nicht übernommen";
                }
            }
            catch (Exception e)
            {
                b.Fader = -1;
                Status[headName] = "Fehler: " + e.Message;
            }
            finally
            {
                b.InFlight = 0;
            }
        }

        /// <summary>Creates / finds the zoom master of every enabled head and aligns its range.</summary>
        public async Task EnsureAllAsync()
        {
            foreach (var h in svc.Config.Heads.ToList())
                if (h.Enabled && h.ZoomEnabled)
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
                var master = await masters.GetParameterMasterByID(head.ZoomMasterId).ConfigureAwait(false)
                             ?? masters.ParameterMasters.FirstOrDefault(m => m.DisplayName == wantedName);

                bool unlabeled = master != null && (string.IsNullOrEmpty(master.DisplayName) || master.DisplayName == master.Name);
                bool labeledByPlugin = master?.DisplayName != null && master.DisplayName.StartsWith(NAME_PREFIX, StringComparison.Ordinal);
                bool owned = master != null && (master.ID == head.OwnedZoomMasterId || labeledByPlugin || (adopt && unlabeled));
                bool setLabel = owned && master.DisplayName != wantedName && (unlabeled || labeledByPlugin);

                if (master == null)
                {
                    if (!svc.Config.AutoCreateHeadMasters)
                    {
                        b.MasterId = null;
                        Status[headName] = "Kein Parameter-Master für den Zoom gewählt (automatisches Anlegen ist aus)";
                        return;
                    }

                    var client = GrpcManager.getInstance().LookupService<Master_gClient>();
                    string newId = await client.CreateMasterAsync(EMasterType.Parameter, wantedName).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(newId))
                    {
                        Status[headName] = "Parameter-Master für den Zoom konnte nicht angelegt werden";
                        return;
                    }
                    owned = true;
                    setLabel = true;
                    head.OwnedZoomMasterId = newId;
                    log.Info("UWB: created parameter master for the zoom of head '{0}'", head.Name);

                    master = await DmxcTools.WaitForFacadeAsync(() => masters.GetParameterMasterByID(newId)).ConfigureAwait(false);
                    if (master == null)
                    {
                        head.ZoomMasterId = newId; // remember it, so that the next attempt does not create another one
                        Status[headName] = "Parameter-Master ist noch nicht verfügbar";
                        return;
                    }
                }

                // take over the zoom range of the real device, if one is linked
                await DevicePositions.ReadSettingsAsync(head).ConfigureAwait(false);

                bool labelFailed = false;
                if (owned)
                {
                    head.OwnedZoomMasterId = master.ID;
                    if (setLabel)
                    {
                        labelFailed = !await master.setParameterAsync(MasterParameters.PARA_DISPLAY_NAME, wantedName).ConfigureAwait(false);
                        if (labelFailed)
                            log.Warn("UWB: unable to set the display name '{0}' on a parameter master", wantedName);
                    }
                    await SetIfDifferentAsync(master, MasterParameters.PARA_MIN, head.ZoomMin).ConfigureAwait(false);
                    await SetIfDifferentAsync(master, MasterParameters.PARA_MAX, head.ZoomMax).ConfigureAwait(false);
                }

                double? min = await GetNumberAsync(master, MasterParameters.PARA_MIN).ConfigureAwait(false);
                double? max = await GetNumberAsync(master, MasterParameters.PARA_MAX).ConfigureAwait(false);
                if (min == null || max == null)
                {
                    Status[headName] = "Min/Max des Parameter-Masters nicht lesbar";
                    return;
                }

                b.Min = min.Value;
                b.Max = max.Value;

                string id = master.ID;
                bool assigned = head.ZoomMasterId != id;
                head.ZoomMasterId = id;
                b.ConfiguredId = id;
                if (b.MasterId != id)
                {
                    b.Fader = -1;
                    b.MasterId = id;
                    Status[headName] = string.Format(CultureInfo.CurrentCulture, "Zoom-Master bereit ({0:0} bis {1:0}°)", b.Min, b.Max);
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
                log.Warn("UWB: preparing the zoom master of head {0} failed: {1}", headName, e.Message);
            }
            finally
            {
                b.Checked = DateTime.UtcNow;
                b.Ensuring = 0;
                gate.Release();
            }
        }

        private static async Task<double?> GetNumberAsync(IMasterFacade master, string parameter)
        {
            object value = await master.getParameterAsync(parameter).ConfigureAwait(false);
            return value is IConvertible c ? c.ToDouble(CultureInfo.InvariantCulture) : (double?)null;
        }

        private static async Task SetIfDifferentAsync(IMasterFacade master, string parameter, double value)
        {
            double? current = await GetNumberAsync(master, parameter).ConfigureAwait(false);
            if (current.HasValue && Math.Abs(current.Value - value) < 0.01)
                return;
            await master.setParameterAsync(parameter, value).ConfigureAwait(false);
        }
    }
}
