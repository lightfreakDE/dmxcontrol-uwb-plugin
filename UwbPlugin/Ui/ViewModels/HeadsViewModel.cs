using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using org.dmxc.lumos.Kernel.PropertyType;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>The moving heads: position, link to DMXControl, calibration and output.</summary>
    public sealed class HeadsViewModel : UwbViewModelBase
    {
        private const string NOT_FOUND = "(nicht gefunden) ";

        private readonly UwbService svc;
        private readonly Action<string> report;
        private HeadRow selected;
        private string headStatus = string.Empty, zoomStatus = string.Empty, tagInputStatus = string.Empty;
        private string calibrationResult = string.Empty, calibrationHint = string.Empty;
        private PointRow selectedPoint;

        public HeadsViewModel(UwbService svc, Action<string> report)
        {
            this.svc = svc;
            this.report = report;
            Heads = new ObservableCollection<HeadRow>(svc.Config.Heads.Select(h => new HeadRow(h)));

            AddCommand = new RelayCommand(Add);
            RemoveCommand = new RelayCommand(Remove, () => Selected != null);
            EnsureMastersCommand = new AsyncRelayCommand(EnsureMastersAsync);
            ReloadListsCommand = new RelayCommand(ReloadLists);
            AddPointCommand = new AsyncRelayCommand(AddPointAsync, () => Selected != null);
            AddEmptyPointCommand = new RelayCommand(AddEmptyPoint, () => Selected != null);
            RemovePointCommand = new RelayCommand(RemovePoint, () => SelectedPoint != null);
            TagPositionCommand = new RelayCommand(TakeTagPosition, () => SelectedPoint != null);
            DevicePositionCommand = new AsyncRelayCommand(TakeDevicePositionAsync, () => SelectedPoint != null);
            CalibrateCommand = new AsyncRelayCommand(CalibrateAsync, () => Selected != null && Selected.Points.Count >= 2);
            DockCommand = new RelayCommand(Dock);

            ReloadLists();
            Selected = Heads.FirstOrDefault();
        }

        public ObservableCollection<HeadRow> Heads { get; }

        /// <summary>Choices of the device picker.</summary>
        public ObservableCollection<DeviceInfo> DeviceList { get; } = new ObservableCollection<DeviceInfo>();

        /// <summary>Choices of the master picker.</summary>
        public ObservableCollection<MasterInfo> MasterList { get; } = new ObservableCollection<MasterInfo>();

        public HeadRow Selected
        {
            get => selected;
            set
            {
                if (!SetProperty(ref selected, value))
                    return;
                CalibrationResult = string.Empty;
                CalibrationHint = string.Empty;
                SelectedPoint = null;
                InvokePropertyChanged(nameof(HasSelection));
                RemoveCommand.NotifyCanExecuteChanged();
                AddPointCommand.NotifyCanExecuteChanged();
                AddEmptyPointCommand.NotifyCanExecuteChanged();
                CalibrateCommand.NotifyCanExecuteChanged();
                Refresh();
            }
        }

        public PointRow SelectedPoint
        {
            get => selectedPoint;
            set
            {
                if (!SetProperty(ref selectedPoint, value))
                    return;
                RemovePointCommand.NotifyCanExecuteChanged();
                TagPositionCommand.NotifyCanExecuteChanged();
                DevicePositionCommand.NotifyCanExecuteChanged();
            }
        }

        public bool HasSelection => Selected != null;

        public string HeadStatus { get => headStatus; private set => SetProperty(ref headStatus, value); }
        public string ZoomStatus { get => zoomStatus; private set => SetProperty(ref zoomStatus, value); }
        public string TagInputStatus { get => tagInputStatus; private set => SetProperty(ref tagInputStatus, value); }

        /// <summary>Choices of the zoom master picker.</summary>
        public ObservableCollection<MasterInfo> ZoomMasterList { get; } = new ObservableCollection<MasterInfo>();
        public string CalibrationResult { get => calibrationResult; private set => SetProperty(ref calibrationResult, value); }

        /// <summary>What the points still need for a better result (empty = nothing).</summary>
        public string CalibrationHint { get => calibrationHint; private set => SetProperty(ref calibrationHint, value); }

        public bool SendToMasters { get => svc.SendToMasters; set { svc.SendToMasters = value; InvokePropertyChanged(); } }
        public bool AutoCreateHeadMasters { get => svc.Config.AutoCreateHeadMasters; set { svc.Config.AutoCreateHeadMasters = value; InvokePropertyChanged(); } }
        public double AimHeight { get => svc.Config.AimHeight; set { svc.Config.AimHeight = value; InvokePropertyChanged(); } }

        public RelayCommand AddCommand { get; }
        public RelayCommand RemoveCommand { get; }
        public AsyncRelayCommand EnsureMastersCommand { get; }
        public RelayCommand ReloadListsCommand { get; }
        public AsyncRelayCommand AddPointCommand { get; }
        public RelayCommand AddEmptyPointCommand { get; }
        public RelayCommand RemovePointCommand { get; }
        public RelayCommand TagPositionCommand { get; }
        public AsyncRelayCommand DevicePositionCommand { get; }
        public AsyncRelayCommand CalibrateCommand { get; }
        public RelayCommand DockCommand { get; }

        /// <summary>Live part, called by the window timer.</summary>
        public void Refresh()
        {
            foreach (var row in Heads)
                row.SetActiveTag(svc.TagInput.EffectiveTag(row.Config));

            string status = null, zoom = null, tagInput = null;
            if (Selected != null)
            {
                tagInput = svc.TagInput.Status(Selected.Config);
                svc.HeadOutput.Status.TryGetValue(Selected.Name, out status);
                svc.ZoomOutput.Status.TryGetValue(Selected.Name, out zoom);
            }
            HeadStatus = status ?? string.Empty;
            ZoomStatus = zoom ?? string.Empty;
            TagInputStatus = tagInput ?? string.Empty;
        }

        /// <summary>The plugin assigned a master or took over a device range in the background.</summary>
        public void OnAssignmentsChanged()
        {
            ReloadLists();
            foreach (var h in Heads)
                h.Refresh();
        }

        /// <summary>Fills the pickers from the project and keeps the stored selections.</summary>
        public void ReloadLists()
        {
            ReloadDevices();
            ReloadMasters();
        }

        /// <summary>
        /// Called now and then: masters may change at any time. Listing the devices is more work, so that is only
        /// repeated while a stored device is still unknown (the project may still be loading).
        /// </summary>
        public void RefreshLists()
        {
            if (Heads.Any(h => !string.IsNullOrEmpty(h.DeviceId) && DeviceList.All(d => d.Id != h.DeviceId || d.Name.StartsWith(NOT_FOUND))))
                ReloadDevices();
            ReloadMasters();
        }

        private void ReloadDevices()
        {
            var devices = new List<DeviceInfo> { new DeviceInfo { Id = string.Empty, Name = "(keins)" } };
            devices.AddRange(DevicePositions.PositionDevices());
            // keep a stored selection visible even if the project does not report it (yet)
            foreach (var h in Heads)
                if (!string.IsNullOrEmpty(h.DeviceId) && devices.All(d => d.Id != h.DeviceId))
                    devices.Add(new DeviceInfo { Id = h.DeviceId, Name = NOT_FOUND + h.DeviceId });
            Replace(DeviceList, devices, d => d.Id + "|" + d.Name);
        }

        private void ReloadMasters()
        {
            var masters = new List<MasterInfo> { new MasterInfo { Id = string.Empty, Name = "(keiner)" } };
            masters.AddRange(DmxcTools.PositionMasters());
            foreach (var h in Heads)
                if (!string.IsNullOrEmpty(h.MasterId) && masters.All(m => m.Id != h.MasterId))
                    masters.Add(new MasterInfo { Id = h.MasterId, Name = NOT_FOUND + h.MasterId });
            Replace(MasterList, masters, m => m.Id + "|" + m.Name);

            var zoomMasters = new List<MasterInfo> { new MasterInfo { Id = string.Empty, Name = "(keiner)" } };
            zoomMasters.AddRange(DmxcTools.ParameterMasters());
            foreach (var h in Heads)
                if (!string.IsNullOrEmpty(h.ZoomMasterId) && zoomMasters.All(m => m.Id != h.ZoomMasterId))
                    zoomMasters.Add(new MasterInfo { Id = h.ZoomMasterId, Name = NOT_FOUND + h.ZoomMasterId });
            Replace(ZoomMasterList, zoomMasters, m => m.Id + "|" + m.Name);
        }

        // replacing the items resets the ComboBox, so it is only done when something changed
        private void Replace<T>(ObservableCollection<T> target, List<T> items, Func<T, string> key)
        {
            if (target.Select(key).SequenceEqual(items.Select(key)))
                return;
            target.Clear();
            foreach (var item in items)
                target.Add(item);
            Selected?.Refresh(); // push the stored selection into the ComboBox again
        }

        private void Add()
        {
            int n = Heads.Count + 1;
            while (Heads.Any(h => h.Name == "Kopf " + n)) n++;
            var row = new HeadRow(new HeadConfig { Name = "Kopf " + n, X = 1 + Heads.Count, Y = 1, Z = 4 });
            Heads.Add(row);
            Selected = row;
        }

        private void Remove()
        {
            var h = Selected;
            if (h == null || !Dialogs.Confirm("Lampe \"" + h.Name + "\" mit Position und Einlernwerten entfernen?", "Lampe entfernen"))
                return;
            Heads.Remove(h);
            Selected = Heads.FirstOrDefault();
        }

        private async Task EnsureMastersAsync()
        {
            report("Master werden angelegt und abgeglichen ...");
            await svc.HeadOutput.EnsureAllAsync();
            await svc.ZoomOutput.EnsureAllAsync();
            OnAssignmentsChanged();
            report(string.Empty);
        }

        /// <summary>The position of the tag of the selected head (the place the lamp is pointed at), or null with a message.</summary>
        private CalibrationPoint TagPoint(HeadRow h)
        {
            int tagId = svc.TagInput.EffectiveTag(h.Config);
            if (!svc.Latest.TryGetValue(tagId, out TagState s) || !s.IsVisible(DateTime.UtcNow))
            {
                CalibrationResult = "Kein aktueller Tag " + tagId + " (Tracking gestartet?)";
                return null;
            }
            return new CalibrationPoint
            {
                X = Math.Round(s.Filtered.X, 3),
                Y = Math.Round(s.Filtered.Y, 3),
                Z = Math.Round(s.Height(svc.Config), 3)
            };
        }

        /// <summary>The pan/tilt the linked device outputs right now, or null with a message.</summary>
        private async Task<Position> DeviceAnglesAsync(HeadRow h)
        {
            if (string.IsNullOrEmpty(h.DeviceId))
            {
                CalibrationResult = "Dafür zuerst das Gerät in DMXControl zuordnen.";
                return null;
            }

            try
            {
                var pos = await DevicePositions.ReadAsync(h.DeviceId);
                if (pos == null)
                    CalibrationResult = "Vom Gerät kommen keine Pan/Tilt-Werte (Verbindung prüfen).";
                return pos;
            }
            catch (Exception e)
            {
                CalibrationResult = "Gerät nicht lesbar: " + e.Message;
                return null;
            }
        }

        /// <summary>Takes a new point: the position from the tag and the angles from the device, as far as both are there.</summary>
        private async Task AddPointAsync()
        {
            var h = Selected;
            if (h == null) return;

            CalibrationResult = string.Empty;
            var point = TagPoint(h);
            string tagMessage = CalibrationResult; // set when there is no tag
            bool haveTag = point != null;
            CalibrationResult = string.Empty;
            var angles = string.IsNullOrEmpty(h.DeviceId) ? null : await DeviceAnglesAsync(h);
            string deviceMessage = CalibrationResult; // set when the device could not be read
            if (!haveTag && angles == null)
            {
                CalibrationResult = tagMessage + (string.IsNullOrEmpty(h.DeviceId) ? " Pan/Tilt können von Hand eingetragen werden." : string.Empty);
                return;
            }

            point = point ?? new CalibrationPoint();
            if (angles != null)
            {
                point.Pan = Math.Round(angles.Pan, 2);
                point.Tilt = Math.Round(angles.Tilt, 2);
            }
            SelectedPoint = h.AddPoint(point);
            CalibrateCommand.NotifyCanExecuteChanged();

            CalibrationResult = string.Format(CultureInfo.CurrentCulture, "Punkt {0} aufgenommen: {1}, {2}.", h.Points.Count,
                haveTag ? "Position vom Tag" : "Position fehlt (kein Tag)",
                angles != null
                    ? string.Format(CultureInfo.CurrentCulture, "Pan {0:0.0}° und Tilt {1:0.0}° vom Gerät", point.Pan, point.Tilt)
                    : "ACHTUNG: Pan/Tilt fehlen und müssen eingetragen werden. " + (string.IsNullOrEmpty(h.DeviceId) ? "Kein Gerät zugeordnet." : deviceMessage));
        }

        private void AddEmptyPoint()
        {
            if (Selected == null) return;
            SelectedPoint = Selected.AddPoint(new CalibrationPoint());
            CalibrateCommand.NotifyCanExecuteChanged();
        }

        private void RemovePoint()
        {
            if (Selected == null || SelectedPoint == null) return;
            Selected.RemovePoint(SelectedPoint);
            SelectedPoint = null;
            CalibrateCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Copies the current tag position into the selected point.</summary>
        private void TakeTagPosition()
        {
            var h = Selected;
            var row = SelectedPoint;
            if (h == null || row == null) return;
            var point = TagPoint(h);
            if (point == null) return;

            row.X = point.X;
            row.Y = point.Y;
            row.Z = point.Z;
            CalibrationResult = "Punkt " + row.Number + ": Position vom Tag übernommen.";
        }

        /// <summary>Copies the pan/tilt the linked device outputs right now into the selected point.</summary>
        private async Task TakeDevicePositionAsync()
        {
            var row = SelectedPoint;
            if (Selected == null || row == null) return;
            var pos = await DeviceAnglesAsync(Selected);
            if (pos == null) return;

            row.Pan = Math.Round(pos.Pan, 2);
            row.Tilt = Math.Round(pos.Tilt, 2);
            CalibrationResult = string.Format(CultureInfo.CurrentCulture, "Punkt {0}: Pan {1:0.0}° und Tilt {2:0.0}° vom Gerät übernommen.", row.Number, row.Pan, row.Tilt);
        }

        private async Task CalibrateAsync()
        {
            var h = Selected;
            if (h == null) return;

            // the offset the device has now: the angles of the points are real angles plus this offset
            await DevicePositions.ReadSettingsAsync(h.Config);
            h.Refresh();

            var fit = Calibration.Fit(h.Config);
            if (!fit.Ok)
            {
                CalibrationResult = fit.Message;
                CalibrationHint = string.Empty;
                return;
            }

            h.PanSign = fit.Head.PanSign;
            h.TiltSign = fit.Head.TiltSign;
            h.PanZero = Math.Round(fit.Head.PanZero, 3);
            h.TiltOffset = Math.Round(fit.Head.TiltOffset, 3);
            h.PanScale = Math.Round(fit.Head.PanScale, 4);
            h.TiltScale = Math.Round(fit.Head.TiltScale, 4);
            h.MountTiltX = Math.Round(fit.Head.MountTiltX, 3);
            h.MountTiltY = Math.Round(fit.Head.MountTiltY, 3);
            for (int i = 0; i < h.Points.Count && i < fit.Errors.Length; i++)
                h.Points[i].Error = fit.Errors[i].ToString("0.00", CultureInfo.CurrentCulture);

            CalibrationResult = fit.Message;
            CalibrationHint = fit.Hint;
        }

        private void Dock()
        {
            string err = UwbGuiPlugin.ShowDockWindow<Uwb3DWindow>();
            report(err == null ? "3D-Fenster geöffnet (im DMXControl-Hauptfenster)." : "3D-Fenster: " + err);
        }
    }
}
