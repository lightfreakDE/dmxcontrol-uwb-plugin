using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Net;
using Lumos.GUI.Net.gClient;
using LumosLIB.Kernel;
using LumosLIB.Kernel.Log;
using LumosProtobuf.Macro;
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
    /// </summary>
    public sealed class TagOffsetMacros
    {
        private const double REFRESH_SECONDS = 5;
        private const double CHECK_SECONDS = 0.1;

        // values arrive as change messages; the macros are only queried while no message came in for a while
        private const double POLL_SECONDS = 0.5;
        private const double QUIET_SECONDS = 2;
        private const double MIDDLE = 0.5;

        private static readonly ILumosLog log = LumosLogger.getInstance<TagOffsetMacros>();

        /// <summary>Macro fader numbers are 1 based; the order defines the meaning.</summary>
        private static readonly (uint Fader, EOffsetValue Value, string Label)[] Faders =
        {
            (1, EOffsetValue.X, "Offset X"),
            (2, EOffsetValue.Y, "Offset Y"),
            (3, EOffsetValue.Height, "Höhe"),
            (4, EOffsetValue.Smoothing, "Nachlaufzeit")
        };

        private const uint RESET_BUTTON = 1;
        private const string RESET_LABEL = "Offsets zurück";

        private sealed class Binding
        {
            public volatile string MacroId;
            public DateTime Checked;
            public int Ensuring;
            public int Resetting;
            public bool ButtonDown;
            public DateTime LastMessage;
        }

        private readonly UwbService svc;
        private readonly TagOffsetStore store;
        private readonly ConcurrentDictionary<int, Binding> bindings = new ConcurrentDictionary<int, Binding>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        private readonly object sync = new object();
        private readonly object applyLock = new object();
        private Macro_gClient listening;
        private DateTime lastRun;
        private DateTime lastPoll;
        private int polling;

        /// <summary>Per tag: problem or preparation state (empty = macro in use).</summary>
        public ConcurrentDictionary<int, string> Status { get; } = new ConcurrentDictionary<int, string>();

        internal TagOffsetMacros(UwbService svc, TagOffsetStore store)
        {
            this.svc = svc;
            this.store = store;
        }

        public static string MacroName(int tagId) => "UWB T" + tagId + " Offset";

        /// <summary>
        /// Called regularly (output loop and window): keeps the macros ready and reads their values. Always works with
        /// the live config: an outdated copy would bring back a macro that was just switched off.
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

            if (active.Count > 0 && (now - lastPoll).TotalSeconds >= POLL_SECONDS && Interlocked.CompareExchange(ref polling, 1, 0) == 0)
            {
                lastPoll = now;
                _ = PollAsync();
            }
        }

        private bool IsActive(int tagId) =>
            svc.Config.Tags.ToList().Any(t => t.TagId == tagId && t.Enabled && t.OffsetMacroEnabled);

        /// <summary>The tag no longer uses its macro: offsets back to zero, macro faders back to the middle.</summary>
        private void Deactivate(int tagId, TagConfig tag)
        {
            string macroId;
            lock (applyLock)
            {
                if (!bindings.TryRemove(tagId, out var b))
                    return;
                macroId = b.MacroId ?? tag?.OffsetMacroId;
                Status.TryRemove(tagId, out _);
                store.Reset(tagId);
            }

            // only when the checkbox was removed (not when the tag is just inactive): otherwise the old fader positions
            // would take effect again as soon as the checkbox is set
            if (!string.IsNullOrEmpty(macroId) && (tag == null || !tag.OffsetMacroEnabled))
                _ = CentreFadersAsync(tagId, macroId);
        }

        private async Task CentreFadersAsync(int tagId, string macroId)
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

        /// <summary>Resets the offsets of a tag; with a macro its faders are moved back to the middle.</summary>
        public async Task ResetAsync(int tagId)
        {
            try
            {
                if (bindings.TryGetValue(tagId, out var b) && b.MacroId != null)
                    await CentreFadersAsync(tagId, b.MacroId).ConfigureAwait(false);
                store.Reset(tagId);
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to reset the offsets of tag {0}: {1}", tagId, e.Message);
            }
        }

        private async Task PollAsync()
        {
            try
            {
                var client = GrpcManager.getInstance().LookupService<Macro_gClient>();
                if (client == null)
                    return;
                Listen(client);

                var requested = DateTime.UtcNow;
                var ids = bindings.Values
                    .Where(b => b.MacroId != null && (requested - b.LastMessage).TotalSeconds > QUIET_SECONDS)
                    .Select(b => b.MacroId)
                    .ToArray();
                if (ids.Length == 0)
                    return;

                var macros = (await client.GetMacrosAsync(ids).ConfigureAwait(false)).ToList();
                foreach (var m in macros)
                    Apply(m, requested);
            }
            catch (Exception e)
            {
                log.Debug("UWB: reading offset macros failed: {0}", e.Message);
            }
            finally
            {
                polling = 0;
            }
        }

        // change messages arrive immediately, so even a short tap on the reset button is seen
        private void Listen(Macro_gClient client)
        {
            if (ReferenceEquals(listening, client))
                return;
            if (listening != null)
                listening.MacroChanged -= Client_MacroChanged;
            listening = client;
            client.MacroChanged += Client_MacroChanged;
        }

        private void Client_MacroChanged(MacroChangedMessage message)
        {
            try
            {
                if (message?.MacroData != null)
                    Apply(message.MacroData, null);
            }
            catch (Exception e)
            {
                log.Debug("UWB: handling a macro change failed: {0}", e.Message);
            }
        }

        /// <summary>Takes over the fader positions and the reset button of one macro.</summary>
        /// <param name="requested">When the values were queried; null for a change message.</param>
        private void Apply(MacroDescriptor macro, DateTime? requested)
        {
            var pair = bindings.FirstOrDefault(kv => kv.Value.MacroId == macro.Id);
            var b = pair.Value;
            if (b == null)
                return;
            int tagId = pair.Key;

            if (requested == null)
                b.LastMessage = DateTime.UtcNow;
            else if (b.LastMessage > requested.Value)
                return; // the answer is older than a message received meanwhile: do not jump back

            var button = macro.Buttons.FirstOrDefault(x => x.Number == RESET_BUTTON);
            bool down = button != null && button.Active;
            bool pressed;
            lock (b)
            {
                pressed = down && !b.ButtonDown;
                b.ButtonDown = down;
            }

            if (pressed && Interlocked.CompareExchange(ref b.Resetting, 1, 0) == 0)
            {
                _ = ResetAsync(tagId).ContinueWith(_ => b.Resetting = 0);
                return;
            }
            if (b.Resetting != 0)
                return; // the faders are on their way to the middle: ignore old positions

            var cfg = svc.Config;
            lock (applyLock)
            {
                if (!bindings.TryGetValue(tagId, out var current) || !ReferenceEquals(current, b) || !IsActive(tagId))
                    return; // switched off in the meantime

                foreach (var f in Faders)
                {
                    var fader = macro.Faders.FirstOrDefault(x => x.Number == f.Fader);
                    if (fader == null)
                        continue;
                    double limit = f.Value == EOffsetValue.Height ? cfg.OffsetRangeHeight
                        : f.Value == EOffsetValue.Smoothing ? cfg.OffsetRangeSmoothing
                        : cfg.OffsetRangeFloor;
                    store.Set(tagId, f.Value, TagOffsetStore.FromFader(fader.FaderPosition, limit), limit);
                }
            }
        }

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

                var client = GrpcManager.getInstance().LookupService<Macro_gClient>();
                var masters = GrpcManager.getInstance().LookupService<Master_gClient>();
                // a project may have no macros at all, but every loaded project has masters: use them as "ready" sign
                if (client == null || masters == null || !(await masters.GetMastersAsync().ConfigureAwait(false)).Any())
                {
                    Status[tagId] = "Warte auf DMXControl";
                    return;
                }

                var all = (await client.GetMacrosAsync().ConfigureAwait(false)).ToList();
                var existing = all.FirstOrDefault(m => m.Id == tag.OffsetMacroId)
                               ?? all.FirstOrDefault(m => m.Name == MacroName(tagId));

                string id = existing?.Id;
                bool configure = existing == null || existing.Faders.Count < Faders.Length;
                if (id == null)
                {
                    id = await client.CreateMacroAsync().ConfigureAwait(false);
                    if (string.IsNullOrEmpty(id))
                    {
                        Status[tagId] = "Makro konnte nicht angelegt werden";
                        return;
                    }
                    log.Info("UWB: created offset macro for tag {0}", tagId);
                }

                if (configure && !await ConfigureAsync(client, id, tagId).ConfigureAwait(false))
                    return; // status already set; tried again later

                bool assigned = tag.OffsetMacroId != id;
                tag.OffsetMacroId = id;
                b.MacroId = id;
                Status.TryRemove(tagId, out _);

                if (assigned)
                {
                    try
                    {
                        svc.Apply();
                        svc.Save();
                    }
                    catch (Exception e)
                    {
                        log.Warn("UWB: unable to save the offset macro assignment: {0}", e.Message);
                    }
                }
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

        /// <summary>Names a macro, gives it four labelled faders in the middle position and the reset button.</summary>
        private async Task<bool> ConfigureAsync(Macro_gClient client, string id, int tagId)
        {
            Lumos.GUI.Facade.Macro.IMacroFacade facade = null;
            // a freshly created macro needs a moment until the GUI knows it
            for (int attempt = 0; attempt < 10 && facade == null; attempt++)
            {
                facade = await GuiMacroManager.getInstance().GetMacroByID(id).ConfigureAwait(false);
                if (facade == null)
                    await Task.Delay(300).ConfigureAwait(false);
            }
            if (facade == null)
            {
                Status[tagId] = "Makro ist noch nicht verfügbar";
                return false;
            }

            bool ok = true;
            ok &= await facade.setParameterAsync(GenericParameter.PARA_NAME, MacroName(tagId)).ConfigureAwait(false);
            await facade.setParameterAsync(MacroParameters.FADERS, (byte)Faders.Length).ConfigureAwait(false);
            await facade.setParameterAsync(MacroParameters.BUTTONS, (byte)RESET_BUTTON).ConfigureAwait(false);

            // the label parameters only exist after the numbers of faders and buttons were set
            await Task.Delay(300).ConfigureAwait(false);
            await facade.reloadParametersAsync().ConfigureAwait(false);
            foreach (var f in Faders)
            {
                ok &= await facade.setParameterAsync(MacroParameters.FADER + " " + f.Fader, f.Label).ConfigureAwait(false);
                await client.SetMacroFaderStateAsync(id, f.Fader, MIDDLE).ConfigureAwait(false);
            }
            ok &= await facade.setParameterAsync(MacroParameters.BUTTON + " " + RESET_BUTTON, RESET_LABEL).ConfigureAwait(false);

            var check = (await client.GetMacrosAsync(id).ConfigureAwait(false)).FirstOrDefault(m => m.Id == id);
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
