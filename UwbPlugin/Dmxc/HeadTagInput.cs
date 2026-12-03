using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumos.GUI.Input.v2;
using LumosLIB.Kernel.Log;
using LumosLIB.Kernel;
using LumosLIB.Tools;
using LumosProtobuf;
using LumosProtobuf.Input;
using org.dmxc.lumos.Kernel.Input.v2;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// One numeric input per head in the Input Assignment of DMXControl ("UWB Tag &lt;head name&gt;"): whatever is wired to it
    /// (executor, master, cue list ...) chooses the tag the head follows. Without a value the tag of the configuration applies.
    /// </summary>
    public sealed class HeadTagInput
    {
        public const string CATEGORY = "UWB";
        private const string ID_PREFIX = "UWB/Tag/";

        private static readonly ILumosLog log = LumosLogger.getInstance<HeadTagInput>();

        private sealed class TagSink : AbstractInputSink
        {
            private readonly Action<string, int?> set;
            private int max;

            private string headName;

            public TagSink(string headId, string headName, int max, Action<string, int?> set)
                : base(ID_PREFIX + headId, "UWB Tag " + headName, ParameterCategoryTools.FromName(CATEGORY))
            {
                HeadId = headId;
                this.headName = headName;
                this.max = max;
                this.set = set;
            }

            public string HeadId { get; }

            protected override string DisplayNameHook() => "UWB Tag " + headName;

            /// <summary>The head was renamed: the input keeps its ID (and so its wiring) and only changes its name.</summary>
            public void Rename(string name)
            {
                if (name == headName) return;
                headName = name;
                OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(DisplayName)));
            }

            public int MaxTag
            {
                get => max;
                set
                {
                    if (value == max) return;
                    max = value;
                    OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Max)));
                }
            }

            public override EWellKnownInputType AutoGraphIOType => EWellKnownInputType.Numeric;
            public override object Min => 0d;
            public override object Max => (double)max;

            public override bool UpdateValue(object newValue)
            {
                if (!LumosTools.TryConvertToDouble(newValue, out double d) || double.IsNaN(d))
                    return false;
                set(HeadId, d < 0 ? (int?)null : (int)Math.Round(d));
                return true;
            }
        }

        private readonly UwbService svc;
        private readonly ConcurrentDictionary<string, TagSink> sinks = new ConcurrentDictionary<string, TagSink>();
        private readonly ConcurrentDictionary<string, int?> chosen = new ConcurrentDictionary<string, int?>();
        private DateTime lastSync = DateTime.MinValue;

        internal HeadTagInput(UwbService svc)
        {
            this.svc = svc;
        }

        /// <summary>The tag chosen through the input assignment (null = none yet, or the head follows no tag).</summary>
        public bool TryGetChosen(string headId, out int? tag) => chosen.TryGetValue(headId, out tag);

        /// <summary>The tag the head follows now: the chosen one, else the one of the configuration.</summary>
        public int EffectiveTag(HeadConfig head) => !string.IsNullOrEmpty(head.Id) && chosen.TryGetValue(head.Id, out int? t) ? (t ?? -1) : head.TagId;

        private void Set(string headId, int? tag)
        {
            chosen[headId] = tag;
            log.Debug("UWB: head {0} follows tag {1} (input assignment)", headId, tag?.ToString(CultureInfo.InvariantCulture) ?? "none");
        }

        /// <summary>Creates / removes the inputs so that they match the heads (cheap, called from the output loop).</summary>
        public void Sync(UwbConfig cfg)
        {
            var now = DateTime.UtcNow;
            if ((now - lastSync).TotalSeconds < 2)
                return;
            lastSync = now;

            try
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

                var heads = cfg.Heads.Where(h => h.Enabled && !string.IsNullOrEmpty(h.Id) && !string.IsNullOrWhiteSpace(h.Name)).ToDictionary(h => h.Id, h => h.Name);
                var names = new HashSet<string>(heads.Keys);
                int max = Math.Max(1, cfg.Tags.Select(t => t.TagId).DefaultIfEmpty(1).Max());
                var manager = InputManager.getInstance();

                foreach (var kv in heads)
                {
                    if (sinks.TryGetValue(kv.Key, out TagSink existing))
                    {
                        existing.MaxTag = max;
                        existing.Rename(kv.Value);
                    }
                    else
                    {
                        var sink = new TagSink(kv.Key, kv.Value, max, Set);
                        if (manager.RegisterSink(sink))
                            sinks[kv.Key] = sink;
                    }
                }

                foreach (var gone in sinks.Keys.Where(k => !names.Contains(k)).ToList())
                {
                    if (sinks.TryRemove(gone, out TagSink s))
                        manager.UnregisterSink(s);
                    chosen.TryRemove(gone, out int? _);
                }
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to register the tag inputs: {0}", e.Message);
            }
        }

        /// <summary>For the UI: what the input of this head does.</summary>
        public string Status(HeadConfig head)
        {
            if (string.IsNullOrEmpty(head.Id) || !sinks.ContainsKey(head.Id))
                return "Eingang noch nicht angemeldet";
            if (!chosen.TryGetValue(head.Id, out int? t))
                return "Eingang \"UWB Tag " + head.Name + "\" bereit (Eingangszuweisung), bisher kein Wert: gilt Tag " + head.TagId;
            return t.HasValue ? "Per Eingangszuweisung: folgt Tag " + t.Value : "Per Eingangszuweisung: folgt keinem Tag";
        }
    }
}
