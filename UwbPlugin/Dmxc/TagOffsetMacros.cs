using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Facade;
using Lumos.GUI.Facade.Macro;
using Lumos.GUI.Net;
using Lumos.GUI.Net.gClient;
using LumosLIB.Kernel;
using LumosLIB.Kernel.Log;
using org.dmxc.lumos.Kernel.Macro;
using UwbPlugin.Core;
using GuiMacroManager = Lumos.GUI.Macro.MacroManager;

namespace UwbPlugin
{
    /// <summary>
    /// Live offsets per tag, operated through an ordinary DMXControl macro, which can be put on executors like a
    /// cuelist (no wiring needed). One macro per tag, "UWB T0 Offset":
    ///   Fader 1..4: Offset X, Offset Y, Höhe, Nachlaufzeit (middle = 0)
    ///   Button 1:   reset all offsets (moves the faders back to the middle)
    /// The values are saved by DMXControl with the project, together with the executor assignment.
    /// Changes arrive through the events of the macro facade, the same ones the DMXControl windows use.
    /// </summary>
    public sealed class TagOffsetMacros
    {
        private const double REFRESH_SECONDS = 5;
        private const double CHECK_SECONDS = 0.1;
        private const double MIDDLE = 0.5;

        private static readonly ILumosLog log = LumosLogger.getInstance<TagOffsetMacros>();

        /// <summary>Macro fader numbers are 1 based; the order defines the meaning.</summary>
        private static readonly (byte Fader, EOffsetValue Value, string Label)[] Faders =
        {
            (1, EOffsetValue.X, "Offset X"),
            (2, EOffsetValue.Y, "Offset Y"),
            (3, EOffsetValue.Height, "Höhe"),
            (4, EOffsetValue.Smoothing, "Nachlaufzeit")
        };

        private const byte RESET_BUTTON = 1;
        private const string RESET_LABEL = "Offsets zurück";

        private sealed class Binding
        {
            /// <summary>The macro whose events are listened to (null while it is being prepared).</summary>
            public IMacroFacade Macro;
            public FacadeChangedEvent<KeyValuePair<uint, double>> FaderHandler;
            public FacadeChangedEvent<KeyValuePair<uint, bool>> ButtonHandler;
            public DateTime Checked;
            public int Ensuring;
        }

        private readonly UwbService svc;
        private readonly TagOffsetStore store;
        private readonly ConcurrentDictionary<int, Binding> bindings = new ConcurrentDictionary<int, Binding>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);

        /// <summary>Guards the bindings together with the offsets, so that a removed macro cannot set values any more.</summary>
        private readonly object sync = new object();
        private DateTime lastRun;

        /// <summary>Per tag: problem or preparation state (empty = macro in use).</summary>
        public ConcurrentDictionary<int, string> Status { get; } = new ConcurrentDictionary<int, string>();

        internal TagOffsetMacros(UwbService svc, TagOffsetStore store)
        {
            this.svc = svc;
            this.store = store;
        }

        public static string MacroName(int tagId) => "UWB T" + tagId + " Offset";

        /// <summary>
        /// Called regularly (output loop and window): keeps one macro per tag ready. Always works with the live
        /// config: an outdated copy would bring back a macro that was just switched off.
        /// </summary>
        public void Update()
        {
            var now = DateTime.UtcNow;
            lock (sync)
            {
                if ((now - lastRun).TotalSeconds < CHECK_SECONDS)
                    return;
                lastRun = now;
            }

            var tags = svc.Config.Tags.ToList();
            var active = tags.Where(t => t.Enabled && t.OffsetMacroEnabled).ToList();
            foreach (int id in bindings.Keys.ToList())
                if (active.All(t => t.TagId != id))
                    Deactivate(id, tags.FirstOrDefault(t => t.TagId == id));

            foreach (var tag in active)
            {
                var b = bindings.GetOrAdd(tag.TagId, _ => new Binding());
                if ((now - b.Checked).TotalSeconds > REFRESH_SECONDS && b.Ensuring == 0)
                    _ = EnsureAsync(tag.TagId);
            }
        }

        /// <summary>Stops listening to all macros (the plugin is switched off).</summary>
        public void Clear()
        {
            lock (sync)
            {
                foreach (var b in bindings.Values)
                    Detach(b);
                bindings.Clear();
                Status.Clear();
            }
        }

        private bool IsActive(int tagId) =>
            svc.Config.Tags.ToList().Any(t => t.TagId == tagId && t.Enabled && t.OffsetMacroEnabled);

        /// <summary>The tag no longer uses its macro: offsets back to zero, macro faders back to the middle.</summary>
        private void Deactivate(int tagId, TagConfig tag)
        {
            string macroId;
            lock (sync)
            {
                if (!bindings.TryRemove(tagId, out var b))
                    return;
                macroId = b.Macro?.ID ?? tag?.OffsetMacroId;
                Detach(b);
                Status.TryRemove(tagId, out _);
                store.Reset(tagId);
            }

            // only when the checkbox was removed (not when the tag is just inactive): otherwise the old fader positions
            // would take effect again as soon as the checkbox is set
            if (!string.IsNullOrEmpty(macroId) && (tag == null || !tag.OffsetMacroEnabled))
                _ = CentreFadersAsync(tagId, macroId);
        }

        /// <summary>Resets the offsets of a tag; with a macro its faders are moved back to the middle.</summary>
        public async Task ResetAsync(int tagId)
        {
            string macroId = bindings.TryGetValue(tagId, out var b) ? b.Macro?.ID : null;
            if (macroId != null)
                await CentreFadersAsync(tagId, macroId).ConfigureAwait(false);
            store.Reset(tagId);
        }

        private static async Task CentreFadersAsync(int tagId, string macroId)
        {
            try
            {
                var client = GrpcManager.getInstance().LookupService<Macro_gClient>();
                foreach (var f in Faders)
                    await client.SetMacroFaderStateAsync(macroId, f.Fader, MIDDLE).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to reset the macro faders of tag {0}: {1}", tagId, e.Message);
            }
        }

        /// <summary>Finds or creates the macro of a tag and listens to it.</summary>
        private async Task EnsureAsync(int tagId)
        {
            var b = bindings.GetOrAdd(tagId, _ => new Binding());
            if (Interlocked.CompareExchange(ref b.Ensuring, 1, 0) != 0)
                return;

            // one at a time, so a macro is never created twice
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var tag = svc.Config.Tags.ToList().FirstOrDefault(t => t.TagId == tagId);
                if (tag == null || !IsActive(tagId))
                    return;

                if (!DmxcTools.ProjectReady)
                {
                    Status[tagId] = "Warte auf DMXControl";
                    return;
                }

                var client = GrpcManager.getInstance().LookupService<Macro_gClient>();
                var macros = GuiMacroManager.getInstance();
                var macro = await macros.GetMacroByID(tag.OffsetMacroId).ConfigureAwait(false)
                            ?? macros.Macros.FirstOrDefault(m => m.Name == MacroName(tagId));

                if (macro == null)
                {
                    string id = await client.CreateMacroAsync().ConfigureAwait(false);
                    if (string.IsNullOrEmpty(id))
                    {
                        Status[tagId] = "Makro konnte nicht angelegt werden";
                        return;
                    }
                    log.Info("UWB: created offset macro for tag {0}", tagId);

                    macro = await DmxcTools.WaitForFacadeAsync(() => macros.GetMacroByID(id)).ConfigureAwait(false);
                    if (macro == null)
                    {
                        tag.OffsetMacroId = id; // remember it, so that the next attempt does not create another one
                        Status[tagId] = "Makro ist noch nicht verfügbar";
                        return;
                    }
                }

                // ask the kernel: DMXControl 3.3.0 has no fader count on the facade
                var current = (await client.GetMacrosAsync(macro.ID).ConfigureAwait(false)).FirstOrDefault(m => m.Id == macro.ID);
                if (current == null)
                    return; // not reachable, tried again later
                if (current.Faders.Count < Faders.Length && !await ConfigureAsync(macro, tagId).ConfigureAwait(false))
                    return; // status already set; tried again later

                bool assigned = tag.OffsetMacroId != macro.ID;
                tag.OffsetMacroId = macro.ID;
                Attach(tagId, b, macro);
                Status.TryRemove(tagId, out _);

                if (assigned)
                    svc.SaveAssignment();
            }
            catch (Exception e)
            {
                Status[tagId] = "Fehler: " + e.Message;
                log.Warn("UWB: preparing the offset macro of tag {0} failed: {1}", tagId, e.Message);
            }
            finally
            {
                b.Checked = DateTime.UtcNow;
                b.Ensuring = 0;
                gate.Release();
            }
        }

        /// <summary>Listens to the macro and takes over its current fader positions.</summary>
        private void Attach(int tagId, Binding b, IMacroFacade macro)
        {
            lock (sync)
            {
                if (!IsCurrent(tagId, b))
                    return; // switched off in the meantime

                if (!ReferenceEquals(b.Macro, macro))
                {
                    Detach(b);
                    b.Macro = macro;
                    b.FaderHandler = (sender, change) => OnFader(tagId, b, change.Key, change.Value);
                    b.ButtonHandler = (sender, change) =>
                    {
                        if (change.Key == RESET_BUTTON && change.Value)
                            _ = ResetAsync(tagId);
                    };
                    macro.FaderValueChanged += b.FaderHandler;
                    macro.ButtonStateChanged += b.ButtonHandler;
                }

                // also repeated at every refresh, in case a change got lost (e.g. while reconnecting)
                foreach (var f in Faders)
                    if (TryGetFader(macro, f.Fader, out double position))
                        Apply(tagId, f.Value, position);
            }
        }

        private static bool TryGetFader(IMacroFacade macro, byte number, out double position)
        {
            try
            {
                position = macro.getFaderValue(number);
                return true;
            }
            catch (NullReferenceException)
            {
                // getFaderValue fails like this while the facade has not received a new fader yet; its event follows
                position = 0;
                return false;
            }
        }

        private static void Detach(Binding b)
        {
            if (b.Macro == null)
                return;
            b.Macro.FaderValueChanged -= b.FaderHandler;
            b.Macro.ButtonStateChanged -= b.ButtonHandler;
            b.Macro = null;
        }

        private bool IsCurrent(int tagId, Binding b) =>
            bindings.TryGetValue(tagId, out var current) && ReferenceEquals(current, b) && IsActive(tagId);

        private void OnFader(int tagId, Binding b, uint number, double position)
        {
            lock (sync)
            {
                if (!IsCurrent(tagId, b))
                    return;
                foreach (var f in Faders)
                    if (f.Fader == number)
                        Apply(tagId, f.Value, position);
            }
        }

        private void Apply(int tagId, EOffsetValue value, double position)
        {
            double limit = svc.Config.OffsetLimit(value);
            store.Set(tagId, value, TagOffsetStore.FromFader(position, limit), limit);
        }

        /// <summary>Names a macro, gives it four labelled faders in the middle position and the reset button.</summary>
        private async Task<bool> ConfigureAsync(IMacroFacade macro, int tagId)
        {
            bool ok = await macro.setParameterAsync(GenericParameter.PARA_NAME, MacroName(tagId)).ConfigureAwait(false);
            await macro.setParameterAsync(MacroParameters.FADERS, (byte)Faders.Length).ConfigureAwait(false);
            await macro.setParameterAsync(MacroParameters.BUTTONS, RESET_BUTTON).ConfigureAwait(false);

            // the label parameters only exist after the numbers of faders and buttons were set
            await Task.Delay(300).ConfigureAwait(false);
            await macro.reloadParametersAsync().ConfigureAwait(false);
            var client = GrpcManager.getInstance().LookupService<Macro_gClient>();
            foreach (var f in Faders)
            {
                ok &= await macro.setParameterAsync(MacroParameters.FADER + " " + f.Fader, f.Label).ConfigureAwait(false);
                await client.SetMacroFaderStateAsync(macro.ID, f.Fader, MIDDLE).ConfigureAwait(false);
            }
            ok &= await macro.setParameterAsync(MacroParameters.BUTTON + " " + RESET_BUTTON, RESET_LABEL).ConfigureAwait(false);

            // ask the kernel (not the facade, which may not have received the changes yet)
            var check = (await client.GetMacrosAsync(macro.ID).ConfigureAwait(false)).FirstOrDefault(m => m.Id == macro.ID);
            if (check == null || check.Faders.Count < Faders.Length || check.Faders.Any(x => Math.Abs(x.FaderPosition - MIDDLE) > 0.01))
            {
                Status[tagId] = "Makro konnte nicht vollständig eingerichtet werden (siehe LumosGUI.log)";
                log.Warn("UWB: offset macro of tag {0} has {1} faders after configuration", tagId, check?.Faders.Count ?? 0);
                return false;
            }
            if (!ok)
                log.Warn("UWB: some names of the offset macro of tag {0} could not be set", tagId);
            return true;
        }
    }
}
