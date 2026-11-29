using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>Anchors, tags and the room.</summary>
    public sealed class SetupViewModel : UwbViewModelBase
    {
        private readonly UwbService svc;
        private readonly Action<string> report;
        private AnchorRow selectedAnchor;
        private TagRow selectedTag;

        public SetupViewModel(UwbService svc, Action<string> report)
        {
            this.svc = svc;
            this.report = report;
            Anchors = new ObservableCollection<AnchorRow>(svc.Config.Anchors.Select(a => new AnchorRow(a)));
            Tags = new ObservableCollection<TagRow>(svc.Config.Tags.Select(t => new TagRow(t)));

            AddAnchorCommand = new RelayCommand(AddAnchor);
            RemoveAnchorCommand = new RelayCommand(RemoveAnchor, () => SelectedAnchor != null);
            AddTagCommand = new RelayCommand(AddTag);
            RemoveTagCommand = new RelayCommand(RemoveTag, () => SelectedTag != null);
            ResetOffsetsCommand = new AsyncRelayCommand(ResetOffsetsAsync);
            DockCommand = new RelayCommand(Dock);
        }

        public ObservableCollection<AnchorRow> Anchors { get; }
        public ObservableCollection<TagRow> Tags { get; }

        public AnchorRow SelectedAnchor
        {
            get => selectedAnchor;
            set { if (SetProperty(ref selectedAnchor, value)) RemoveAnchorCommand.NotifyCanExecuteChanged(); }
        }

        public TagRow SelectedTag
        {
            get => selectedTag;
            set { if (SetProperty(ref selectedTag, value)) RemoveTagCommand.NotifyCanExecuteChanged(); }
        }

        public double RoomXMin { get => svc.Config.RoomXMin; set { svc.Config.RoomXMin = value; InvokePropertyChanged(); } }
        public double RoomXMax { get => svc.Config.RoomXMax; set { svc.Config.RoomXMax = value; InvokePropertyChanged(); } }
        public double RoomYMin { get => svc.Config.RoomYMin; set { svc.Config.RoomYMin = value; InvokePropertyChanged(); } }
        public double RoomYMax { get => svc.Config.RoomYMax; set { svc.Config.RoomYMax = value; InvokePropertyChanged(); } }
        public double TagHeight { get => svc.Config.TagHeight; set { svc.Config.TagHeight = value; InvokePropertyChanged(); } }

        public RelayCommand AddAnchorCommand { get; }
        public RelayCommand RemoveAnchorCommand { get; }
        public RelayCommand AddTagCommand { get; }
        public RelayCommand RemoveTagCommand { get; }
        public AsyncRelayCommand ResetOffsetsCommand { get; }
        public RelayCommand DockCommand { get; }

        /// <summary>Takes over the live values; returns the names of silent anchors.</summary>
        public IReadOnlyList<int> Refresh()
        {
            var latest = svc.Latest;
            var diags = svc.Tracker.Diagnostics;

            // tags that send data but are not configured yet appear automatically
            foreach (var id in latest.Keys.Concat(diags.Keys).Distinct().ToList())
                if (Tags.All(t => t.TagId != id))
                    Tags.Add(new TagRow(new TagConfig { TagId = id }));

            foreach (var row in Tags)
            {
                latest.TryGetValue(row.TagId, out TagState state);
                diags.TryGetValue(row.TagId, out TagDiag diag);
                svc.OffsetMacros.Status.TryGetValue(row.TagId, out string macroProblem);
                row.Update(state, diag, svc.Offsets.Get(row.TagId), macroProblem);
            }

            // measured distances per anchor: for the selected tag, otherwise the most recently updated one
            TagDiag shown = null;
            if (SelectedTag != null)
                diags.TryGetValue(SelectedTag.TagId, out shown);
            if (shown == null)
                shown = diags.Values.OrderByDescending(d => d.Time).FirstOrDefault();
            bool fresh = shown?.RangesMeters != null && (DateTime.UtcNow - shown.Time).TotalSeconds <= TagState.ShowForSeconds;

            var silent = new List<int>();
            foreach (var a in Anchors)
            {
                bool missing = svc.AnchorOk(a.Id) == false;
                a.IsMissing = missing;
                if (missing)
                {
                    a.LiveDistance = "keine Daten";
                    silent.Add(a.Id);
                }
                else
                {
                    a.LiveDistance = fresh && shown.RangesMeters.TryGetValue(a.Id, out double d) ? d.ToString("0.00", CultureInfo.CurrentCulture) : "-";
                }
            }
            return silent;
        }

        private void AddAnchor()
        {
            int id = Anchors.Count == 0 ? 0 : Anchors.Max(a => a.Id) + 1;
            var row = new AnchorRow(new AnchorConfig { Id = id });
            Anchors.Add(row);
            SelectedAnchor = row;
        }

        private void RemoveAnchor()
        {
            var a = SelectedAnchor;
            if (a != null && Dialogs.Confirm("Anker A" + a.Id + " mit seiner Position entfernen?", "Anker entfernen"))
                Anchors.Remove(a);
        }

        private void AddTag()
        {
            int id = Tags.Count == 0 ? 0 : Tags.Max(t => t.TagId) + 1;
            var row = new TagRow(new TagConfig { TagId = id });
            Tags.Add(row);
            SelectedTag = row;
        }

        private void RemoveTag()
        {
            if (SelectedTag != null)
                Tags.Remove(SelectedTag);
        }

        private async Task ResetOffsetsAsync()
        {
            var rows = SelectedTag != null ? new[] { SelectedTag } : Tags.ToArray();
            foreach (var row in rows)
                await svc.OffsetMacros.ResetAsync(row.TagId);
        }

        private void Dock()
        {
            string err = UwbGuiPlugin.ShowDockWindow<UwbLiveWindow>();
            report(err == null ? "Live-Fenster geöffnet (im DMXControl-Hauptfenster)." : "Live-Fenster: " + err);
        }
    }
}
