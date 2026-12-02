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
    /// <summary>The moving heads: position, link to DMXControl, calibration and output.</summary>
    public sealed class HeadsViewModel : UwbViewModelBase
    {
        private const string NOT_FOUND = "(nicht gefunden) ";

        private readonly UwbService svc;
        private readonly Action<string> report;
        private HeadRow selected;
        private string headStatus = string.Empty;
        private string calibrationResult = string.Empty;

        public HeadsViewModel(UwbService svc, Action<string> report)
        {
            this.svc = svc;
            this.report = report;
            Heads = new ObservableCollection<HeadRow>(svc.Config.Heads.Select(h => new HeadRow(h)));

            AddCommand = new RelayCommand(Add);
            RemoveCommand = new RelayCommand(Remove, () => Selected != null);
            EnsureMastersCommand = new AsyncRelayCommand(EnsureMastersAsync);
            ReloadListsCommand = new RelayCommand(ReloadLists);
            TagPositionCommand = new RelayCommand<string>(point => TakeTagPosition(int.Parse(point)), _ => Selected != null);
            DevicePositionCommand = new AsyncRelayCommand<string>(point => TakeDevicePositionAsync(int.Parse(point)), _ => Selected != null);
            CalibrateCommand = new AsyncRelayCommand(CalibrateAsync, () => Selected != null);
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
                InvokePropertyChanged(nameof(HasSelection));
                RemoveCommand.NotifyCanExecuteChanged();
                TagPositionCommand.NotifyCanExecuteChanged();
                DevicePositionCommand.NotifyCanExecuteChanged();
                CalibrateCommand.NotifyCanExecuteChanged();
                Refresh();
            }
        }

        public bool HasSelection => Selected != null;

        public string HeadStatus { get => headStatus; private set => SetProperty(ref headStatus, value); }
        public string CalibrationResult { get => calibrationResult; private set => SetProperty(ref calibrationResult, value); }

        public bool SendToMasters { get => svc.SendToMasters; set { svc.SendToMasters = value; InvokePropertyChanged(); } }
        public bool AutoCreateHeadMasters { get => svc.Config.AutoCreateHeadMasters; set { svc.Config.AutoCreateHeadMasters = value; InvokePropertyChanged(); } }
        public double AimHeight { get => svc.Config.AimHeight; set { svc.Config.AimHeight = value; InvokePropertyChanged(); } }

        public RelayCommand AddCommand { get; }
        public RelayCommand RemoveCommand { get; }
        public AsyncRelayCommand EnsureMastersCommand { get; }
        public RelayCommand ReloadListsCommand { get; }
        public RelayCommand<string> TagPositionCommand { get; }
        public AsyncRelayCommand<string> DevicePositionCommand { get; }
        public AsyncRelayCommand CalibrateCommand { get; }
        public RelayCommand DockCommand { get; }

        /// <summary>Live part, called by the window timer.</summary>
        public void Refresh()
        {
            string status = null;
            if (Selected != null)
                svc.HeadOutput.Status.TryGetValue(Selected.Name, out status);
            HeadStatus = status ?? string.Empty;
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
            report("Position-Master werden angelegt und abgeglichen ...");
            await svc.HeadOutput.EnsureAllAsync();
            OnAssignmentsChanged();
            report(string.Empty);
        }

        /// <summary>Copies the current tag position into reference point 1 or 2 of the selected head.</summary>
        private void TakeTagPosition(int point)
        {
            var h = Selected;
            if (h == null) return;
            if (!svc.Latest.TryGetValue(h.TagId, out TagState s) || !s.IsVisible(DateTime.UtcNow))
            {
                CalibrationResult = "Kein aktueller Tag " + h.TagId + " (Tracking gestartet?)";
                return;
            }

            double x = Math.Round(s.Filtered.X, 3), y = Math.Round(s.Filtered.Y, 3), z = Math.Round(s.Height(svc.Config), 3);
            if (point == 1) { h.Ref1X = x; h.Ref1Y = y; h.Ref1Z = z; }
            else { h.Ref2X = x; h.Ref2Y = y; h.Ref2Z = z; }
            CalibrationResult = "Punkt " + point + ": Position vom Tag übernommen.";
        }

        /// <summary>Copies the pan/tilt the linked device outputs right now into reference point 1 or 2.</summary>
        private async Task TakeDevicePositionAsync(int point)
        {
            var h = Selected;
            if (h == null) return;
            if (string.IsNullOrEmpty(h.DeviceId))
            {
                CalibrationResult = "Dafür zuerst das Gerät in DMXControl zuordnen.";
                return;
            }

            try
            {
                var pos = await DevicePositions.ReadAsync(h.DeviceId);
                if (pos == null)
                {
                    CalibrationResult = "Vom Gerät kommen keine Pan/Tilt-Werte (Verbindung prüfen).";
                    return;
                }
                double pan = Math.Round(pos.Pan, 2), tilt = Math.Round(pos.Tilt, 2);
                if (point == 1) { h.Ref1Pan = pan; h.Ref1Tilt = tilt; }
                else { h.Ref2Pan = pan; h.Ref2Tilt = tilt; }
                CalibrationResult = string.Format(CultureInfo.CurrentCulture, "Punkt {0}: Pan {1:0.0}° und Tilt {2:0.0}° vom Gerät übernommen.", point, pan, tilt);
            }
            catch (Exception e)
            {
                CalibrationResult = "Gerät nicht lesbar: " + e.Message;
            }
        }

        private async Task CalibrateAsync()
        {
            var h = Selected;
            if (h == null) return;

            // the offset the device has now: the angles of the reference points are real angles plus this offset
            await DevicePositions.ReadSettingsAsync(h.Config);
            h.Refresh();

            var cal = Aiming.CalibrateTwoPoints(h.Config, out double err);
            h.PanSign = cal.PanSign;
            h.TiltSign = cal.TiltSign;
            h.PanZero = Math.Round(cal.PanZero, 2);
            h.TiltOffset = Math.Round(cal.TiltOffset, 2);

            CalibrationResult = err < 2
                ? string.Format(CultureInfo.CurrentCulture, "Eingelernt. Restfehler am zweiten Punkt: {0:0.0}°", err)
                : string.Format(CultureInfo.CurrentCulture, "Restfehler {0:0.0}° ist groß: Lampenposition, Punkte und Pan/Tilt-Werte prüfen.", err);
        }

        private void Dock()
        {
            string err = UwbGuiPlugin.ShowDockWindow<Uwb3DWindow>();
            report(err == null ? "3D-Fenster geöffnet (im DMXControl-Hauptfenster)." : "3D-Fenster: " + err);
        }
    }
}
