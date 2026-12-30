using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumos.GUI.Input.v2;
using LumosLIB.Kernel.Log;
using LumosLIB.Tools;
using LumosProtobuf.Input;
using org.dmxc.lumos.Kernel.Input.v2.Nodes;
using org.dmxc.lumos.Kernel.Input.v2.PluginNodes;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// The node type "UWB Head" in the Input Assignment of DMXControl. Each head is one element of the type: the input "Tag" chooses the tag the head
    /// follows (wire an executor, a master, a cue list ... to it), the output "Active tag" returns the tag it follows now.
    /// Without a value at the input the tag of the configuration applies.
    /// </summary>
    public sealed class HeadTagInput
    {
        public const string CATEGORY = "UWB";
        public const string TYPE_ID = "Head";
        public const string TAG_PORT_ID = "Tag";
        public const string ACTIVE_TAG_PORT_ID = "ActiveTag";

        /// <summary>-1 at the input or the output: the head follows no tag.</summary>
        public const int NO_TAG = -1;

        /// <summary>The module accepts tag IDs 0 to 63 (see ModuleSettings), so this is the range of the input.</summary>
        public const int MAX_TAG = 63;

        /// <summary>The sinks of the first versions of the plugin ("UWB/Tag/" + head key): projects with them are converted into the node.</summary>
        private const string LEGACY_SINK_PREFIX = "UWB/Tag/";

        private static readonly ILumosLog log = LumosLogger.getInstance<HeadTagInput>();

        private readonly UwbService svc;
        private readonly ConcurrentDictionary<string, int?> chosen = new ConcurrentDictionary<string, int?>();
        private readonly Dictionary<string, int> published = new Dictionary<string, int>();
        private IPluginNodeType type;
        private string elementsSignature;
        private HashSet<string> elementIds = new HashSet<string>();
        private DateTime lastSync = DateTime.MinValue;

        internal HeadTagInput(UwbService svc)
        {
            this.svc = svc;
        }

        /// <summary>The tag chosen through the input assignment (null = none yet, or the head follows no tag).</summary>
        public bool TryGetChosen(string headId, out int? tag) => chosen.TryGetValue(headId, out tag);

        /// <summary>The tag the head follows now: the chosen one, else the one of the configuration.</summary>
        public int EffectiveTag(HeadConfig head) => !string.IsNullOrEmpty(head.Id) && chosen.TryGetValue(head.Id, out int? t) ? (t ?? -1) : head.TagId;

        private static NodeTypeBuilder CreateBuilder()
        {
            return NodeTypeBuilder.Create(UwbGuiPlugin.PLUGIN_ID, TYPE_ID, "UWB Kopf")
                .WithCategory(CATEGORY)
                .WithDescription("Ein Moving Head, der einem UWB-Tag folgt: Der Eingang wählt den Tag (0 bis 63, -1 = keiner), der Ausgang nennt den Tag, dem der Kopf gerade folgt")
                .WithVersion(2)
                .AddInput(TAG_PORT_ID, "Tag", EWellKnownInputType.Numeric, (double)NO_TAG, (double)MAX_TAG, step: 1.0, valueType: typeof(int),
                    description: "Tag-ID, dem die Lampe folgt; -1 = kein Tag")
                .AddOutput(ACTIVE_TAG_PORT_ID, "Aktiver Tag", EWellKnownInputType.Numeric, (double)NO_TAG, (double)MAX_TAG)
                // the sinks of the first versions: one per head, the rest of the ID is the key of the head
                .AddLegacyMappingPrefix(LEGACY_SINK_PREFIX, true, TAG_PORT_ID);
        }

        private void OnInput(object sender, PluginNodeInputEventArgs args)
        {
            if (args.PortID != TAG_PORT_ID)
                return;
            if (!LumosTools.TryConvertToDouble(args.Value, out double d) || double.IsNaN(d))
                return;

            int? tag = d < 0 ? (int?)null : (int)Math.Min(MAX_TAG, Math.Round(d));
            chosen[args.ElementID] = tag;
            log.Debug("UWB: head {0} follows tag {1} (input assignment)", args.ElementID, tag?.ToString(CultureInfo.InvariantCulture) ?? "none");
        }

        /// <summary>Registers the node type, keeps its elements (the heads) up to date and reports the active tags. Cheap: called from the output loop.</summary>
        public void Sync(UwbConfig cfg, bool force = false)
        {
            var now = DateTime.UtcNow;
            bool due = force || (now - lastSync).TotalSeconds >= 2;
            if (due)
            {
                lastSync = now;
                try
                {
                    SyncType(cfg);
                }
                catch (Exception e)
                {
                    log.Warn("UWB: unable to register the node type: {0}", e.Message);
                }
            }

            try
            {
                PublishActiveTags(cfg);
            }
            catch (Exception e)
            {
                log.Debug("UWB: unable to report the active tags: {0}", e.Message);
            }
        }

        private void SyncType(UwbConfig cfg)
        {
            // old configurations and new heads get their fixed key; it has to be stored, or the wiring would be lost
            bool assigned = false;
            foreach (var live in svc.Config.Heads.ToList().Where(h => string.IsNullOrEmpty(h.Id)))
            {
                live.Id = Guid.NewGuid().ToString("N");
                assigned = true;
            }
            if (assigned)
            {
                svc.SaveAssignment();
                return;
            }

            var heads = cfg.Heads.Where(h => h.Enabled && !string.IsNullOrEmpty(h.Id) && !string.IsNullOrWhiteSpace(h.Name)).ToList();

            if (type == null)
            {
                type = InputManager.getInstance().RegisterPluginNodeType(CreateBuilder());
                type.InputChanged += OnInput;
                elementsSignature = null;
            }

            string signature = string.Join("|", heads.Select(h => h.Id + "=" + h.Name));
            if (signature != elementsSignature)
            {
                // a renamed head keeps its element ID and so its wiring: only its name changes
                type.SetElements(heads.Select(h => new NodeElement(h.Id, h.Name, CATEGORY, null)).ToList());
                elementIds = new HashSet<string>(heads.Select(h => h.Id));
                elementsSignature = signature;
                published.Clear();
            }

            foreach (var gone in chosen.Keys.Where(k => !elementIds.Contains(k)).ToList())
                chosen.TryRemove(gone, out int? _);
        }

        private void PublishActiveTags(UwbConfig cfg)
        {
            var current = type;
            if (current == null)
                return;

            foreach (var head in cfg.Heads.Where(h => h.Enabled && !string.IsNullOrEmpty(h.Id) && elementIds.Contains(h.Id)))
            {
                int tag = EffectiveTag(head);
                if (published.TryGetValue(head.Id, out int last) && last == tag)
                    continue;
                current.SetOutputValue(head.Id, ACTIVE_TAG_PORT_ID, (double)tag);
                published[head.Id] = tag;
            }
        }

        /// <summary>For the UI: what the node of this head does.</summary>
        public string Status(HeadConfig head)
        {
            if (string.IsNullOrEmpty(head.Id) || type == null || !elementIds.Contains(head.Id))
                return "Node noch nicht angemeldet";
            if (!chosen.TryGetValue(head.Id, out int? t))
                return "Node \"UWB Kopf\" mit Element \"" + head.Name + "\" bereit (Eingangszuweisung), bisher kein Wert: gilt Tag " + head.TagId;
            return t.HasValue ? "Per Eingangszuweisung: folgt Tag " + t.Value : "Per Eingangszuweisung: folgt keinem Tag";
        }
    }
}
