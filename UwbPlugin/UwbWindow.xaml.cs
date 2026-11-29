using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>Tag configuration plus live values for the grid.</summary>
    public sealed class TagRow : INotifyPropertyChanged
    {
        public TagConfig Config { get; }

        public TagRow(TagConfig c)
        {
            Config = c;
        }

        public int TagId { get => Config.TagId; set => Config.TagId = value; }
        public bool Enabled { get => Config.Enabled; set => Config.Enabled = value; }
        public string MasterId
        {
            get => Config.MasterId;
            set
            {
                if (value == null)
                    return; // the ComboBox writes null while its item list is being replaced: never wipe the saved master
                Config.MasterId = value;
                OnChanged(nameof(MasterId));
            }
        }

        public void NotifyMasterChanged() => OnChanged(nameof(MasterId));

        public string LiveX { get; private set; } = "-";
        public string LiveY { get; private set; } = "-";
        public string LivePan { get; private set; } = "-";
        public string LiveTilt { get; private set; } = "-";
        public string LiveError { get; private set; } = "-";
        public string LiveAnchors { get; private set; } = "-";
        public string LiveRanges { get; private set; } = "-";
        public string LiveWarning { get; private set; } = string.Empty;
        public string LiveSend { get; private set; } = "-";
        public string LiveRate { get; private set; } = "-";

        public void Update(TagState s, TagDiag diag, string sendInfo)
        {
            bool diagFresh = diag != null && (DateTime.UtcNow - diag.Time).TotalSeconds < 2;
            LiveRanges = diagFresh ? diag.Ranges : "-";
            LiveRate = diagFresh && diag.RateHz > 0 ? diag.RateHz.ToString("0.0", CultureInfo.CurrentCulture) : "-";
            OnChanged(nameof(LiveRate));
            LiveWarning = diagFresh ? (diag.Warning ?? string.Empty) : string.Empty;
            LiveSend = string.IsNullOrEmpty(Config.MasterId) ? "Kein Master gewählt" : (sendInfo ?? "noch nichts gesendet");
            OnChanged(nameof(LiveRanges)); OnChanged(nameof(LiveWarning)); OnChanged(nameof(LiveSend));

            var ci = CultureInfo.CurrentCulture;
            if (s == null || (DateTime.UtcNow - s.Timestamp).TotalSeconds > 2)
            {
                LiveX = LiveY = LivePan = LiveTilt = LiveError = LiveAnchors = "-";
            }
            else
            {
                LiveX = s.Filtered.X.ToString("0.00", ci);
                LiveY = s.Filtered.Y.ToString("0.00", ci);
                LivePan = s.Pan.ToString("0.00", ci);
                LiveTilt = s.Tilt.ToString("0.00", ci);
                LiveError = (s.RmsError * 100).ToString("0.0", ci);
                LiveAnchors = s.AnchorsUsed.ToString(ci);
            }
            OnChanged(nameof(LiveX)); OnChanged(nameof(LiveY)); OnChanged(nameof(LivePan));
            OnChanged(nameof(LiveTilt)); OnChanged(nameof(LiveError)); OnChanged(nameof(LiveAnchors));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    /// <summary>Binding root of the window: config + extra lists.</summary>
    public sealed class UwbViewModel
    {
        public UwbConfig Config { get; }
        public ObservableCollection<AnchorConfig> Anchors { get; }
        public ObservableCollection<TagRow> Tags { get; } = new ObservableCollection<TagRow>();
        public ObservableCollection<HeadConfig> Heads { get; }
        public ObservableCollection<MasterInfo> MasterList { get; } = new ObservableCollection<MasterInfo>();
        public ObservableCollection<DeviceInfo> DeviceList { get; } = new ObservableCollection<DeviceInfo>();

        public UwbViewModel(UwbConfig cfg)
        {
            Config = cfg;
            Anchors = new ObservableCollection<AnchorConfig>(cfg.Anchors);
            foreach (var t in cfg.Tags) Tags.Add(new TagRow(t));
            Heads = new ObservableCollection<HeadConfig>(cfg.Heads);
        }

        // pass-through for bindings in the window (DataContext is this object)
        public string PortName { get => Config.PortName; set => Config.PortName = value; }
        public int BaudRate { get => Config.BaudRate; set => Config.BaudRate = value; }
        public bool Simulation { get => Config.Simulation; set => Config.Simulation = value; }
        public bool DtrEnable { get => Config.DtrEnable; set => Config.DtrEnable = value; }
        public string StartupCommand { get => Config.StartupCommand; set => Config.StartupCommand = value; }
        public bool AutoStart { get => Config.AutoStart; set => Config.AutoStart = value; }
        public bool Is3D { get => Config.Is3D; set => Config.Is3D = value; }
        public double TagHeight { get => Config.TagHeight; set => Config.TagHeight = value; }
        public double RoomXMin { get => Config.RoomXMin; set => Config.RoomXMin = value; }
        public double RoomXMax { get => Config.RoomXMax; set => Config.RoomXMax = value; }
        public double RoomYMin { get => Config.RoomYMin; set => Config.RoomYMin = value; }
        public double RoomYMax { get => Config.RoomYMax; set => Config.RoomYMax = value; }
        public bool OutsideHold { get => Config.OutsideHold; set => Config.OutsideHold = value; }
        public double AimHeight { get => Config.AimHeight; set => Config.AimHeight = value; }
        public bool AutoCreateHeadMasters { get => Config.AutoCreateHeadMasters; set => Config.AutoCreateHeadMasters = value; }
        public bool InvertX { get => Config.InvertX; set => Config.InvertX = value; }
        public bool InvertY { get => Config.InvertY; set => Config.InvertY = value; }
        public bool SwapXY { get => Config.SwapXY; set => Config.SwapXY = value; }
        public double SmoothingTime { get => Config.SmoothingTime; set => Config.SmoothingTime = value; }
        public double Deadband { get => Config.Deadband; set => Config.Deadband = value; }
        public double MaxSpeed { get => Config.MaxSpeed; set => Config.MaxSpeed = value; }
        public bool SendToMasters { get => UwbService.Instance.SendToMasters; set => UwbService.Instance.SendToMasters = value; }

        /// <summary>Writes the observable lists back into the config object.</summary>
        public void Commit()
        {
            Config.Anchors = Anchors.ToList();
            Config.Tags = Tags.Select(t => t.Config).ToList();
            Config.Heads = Heads.ToList();
        }
    }

    public partial class UwbWindow : Window
    {
        private readonly UwbService svc = UwbService.Instance;
        private readonly UwbViewModel vm;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly Queue<string> pendingLog = new Queue<string>();
        private int tick;

        public UwbWindow()
        {
            InitializeComponent();
            vm = new UwbViewModel(svc.Config);
            DataContext = vm;
            TagGrid.ItemsSource = vm.Tags;

            RefreshPorts();
            SelectUnit();
            UpdateStartButton();

            svc.Tracker.LineReceived += Tracker_LineReceived;
            svc.StatusChanged += Svc_StatusChanged;
            svc.HeadOutput.MastersChanged += HeadOutput_MastersChanged;
            StatusText.Text = string.Empty;
            UpdateConnection();

            timer.Tick += Timer_Tick;
            timer.Start();
            FillMasterList(new MasterInfo[0]);
            FillDeviceList();
            Loaded += async (s, e) => { FillDeviceList(); await ReloadMastersAsync(); };
            Closed += UwbWindow_Closed;
        }

        private void UwbWindow_Closed(object sender, EventArgs e)
        {
            closed = true;
            timer.Stop();
            svc.Tracker.LineReceived -= Tracker_LineReceived;
            svc.StatusChanged -= Svc_StatusChanged;
            svc.HeadOutput.MastersChanged -= HeadOutput_MastersChanged;
            vm.Commit();
            svc.Apply();
            svc.Save();
        }

        private void Tracker_LineReceived(string line)
        {
            // called from the serial thread: queue only, the UI timer drains it
            lock (pendingLog)
            {
                if (pendingLog.Count < 500) pendingLog.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line);
            }
        }

        private void Svc_StatusChanged(string s) => Dispatcher.BeginInvoke(new Action(() =>
        {
            StatusText.Text = s;
            UpdateStartButton();
            UpdateConnection();
        }));

        private long lastLineCount;
        private DateTime lastRateTime = DateTime.UtcNow;
        private double linesPerSec;

        /// <summary>Big, always visible connection indicator in the header.</summary>
        private void UpdateConnection()
        {
            var src = svc.Source;
            if (!svc.Running || src == null)
            {
                SetConn("Gestoppt", "Auf \"Start\" klicken, um die Verbindung aufzubauen.", "LColor.Foreground.Disabled01", Colors.Gray);
                return;
            }

            string kind = svc.Config.Simulation ? "Simulation" : svc.Config.PortName;
            if (!src.Connected)
            {
                SetConn("Nicht verbunden", svc.Status, "LColor.Foreground.Error", Colors.Red);
                return;
            }

            if (src.LineCount == 0)
            {
                SetConn("Verbunden mit " + kind, "Warte auf Daten vom Anker ... (noch keine Zeile empfangen)", "LColor.Foreground.Warning", Colors.Orange);
                return;
            }

            double age = (DateTime.UtcNow - src.LastDataUtc).TotalSeconds;
            if (age > 3)
                SetConn("Verbunden mit " + kind, string.Format(CultureInfo.CurrentCulture, "Seit {0:0} s keine Daten mehr empfangen", age), "LColor.Foreground.Warning", Colors.Orange);
            else
                SetConn("Verbunden mit " + kind, string.Format(CultureInfo.CurrentCulture, "{0:0} Zeilen/s, {1} gesamt, {2} Positionen berechnet, {3} ohne Lösung",
                    linesPerSec, src.LineCount, svc.Tracker.FramesParsed, svc.Tracker.FramesFailed), "LColor.Foreground.Success", Colors.LimeGreen);
        }

        private void SetConn(string text, string detail, string colorKey, Color fallback)
        {
            Color c = TryFindResource(colorKey) is Color found ? found : fallback;
            ConnDot.Fill = new SolidColorBrush(c);
            ConnText.Text = text;
            ConnDetail.Text = detail;
        }


        private void CmdBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter) SendCmd_Click(sender, e);
        }

        private void SendCmd_Click(object sender, RoutedEventArgs e)
        {
            string cmd = CmdBox.Text?.Trim();
            if (string.IsNullOrEmpty(cmd)) return;
            bool ok = svc.SendCommand(cmd);
            LogList.Items.Add((ok ? ">> " : "(nicht gesendet, keine Verbindung) >> ") + cmd);
            if (ok) CmdBox.Clear();
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            tick++;
            if (tick % 5 == 0)
            {
                long n = svc.Source?.LineCount ?? 0;
                double dt = (DateTime.UtcNow - lastRateTime).TotalSeconds;
                if (dt > 0.1)
                {
                    linesPerSec = n >= lastLineCount ? (n - lastLineCount) / dt : 0;
                    lastLineCount = n;
                    lastRateTime = DateTime.UtcNow;
                }
            }
            if (tick % 2 == 0) UpdateConnection();

            // push UI edits into the tracker twice per second
            if (tick % 5 == 0)
            {
                vm.Commit();
                svc.Apply();
            }

            // log
            List<string> lines = null;
            lock (pendingLog)
            {
                if (pendingLog.Count > 0)
                {
                    lines = pendingLog.ToList();
                    pendingLog.Clear();
                }
            }
            if (lines != null && LogPause.IsChecked != true)
            {
                foreach (var l in lines.Skip(Math.Max(0, lines.Count - 20))) LogList.Items.Add(l);
                while (LogList.Items.Count > 200) LogList.Items.RemoveAt(0);
                if (LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
            }

            // tags: auto-add unknown tags, update live values
            var latest = svc.Latest;
            var diags = svc.Tracker.Diagnostics;
            foreach (var id in latest.Keys.Concat(diags.Keys).Distinct().ToList())
                if (vm.Tags.All(t => t.TagId != id))
                    vm.Tags.Add(new TagRow(new TagConfig { TagId = id }));
            foreach (var row in vm.Tags)
            {
                latest.TryGetValue(row.TagId, out TagState st);
                diags.TryGetValue(row.TagId, out TagDiag dg);
                svc.SendInfo.TryGetValue(row.TagId, out string si);
                row.Update(st, dg, si);
            }
            // measured distances per anchor: for the selected tag, otherwise the most recently updated one
            TagDiag shown = null;
            if (TagGrid.SelectedItem is TagRow sel)
                diags.TryGetValue(sel.TagId, out shown);
            if (shown == null)
                shown = diags.Values.OrderByDescending(d => d.Time).FirstOrDefault();
            bool fresh = shown?.RangesMeters != null && (DateTime.UtcNow - shown.Time).TotalSeconds < 2;
            foreach (var a in vm.Anchors)
                a.LiveDistance = fresh && shown.RangesMeters.TryGetValue(a.Id, out double dm)
                    ? dm.ToString("0.00", CultureInfo.CurrentCulture)
                    : "-";

            // silent anchors: red in the table and named in the status line
            var silent = new List<int>();
            foreach (var a in vm.Anchors)
            {
                bool missing = svc.AnchorOk(a.Id) == false;
                a.IsMissing = missing;
                if (missing)
                {
                    a.LiveDistance = "keine Daten";
                    silent.Add(a.Id);
                }
            }

            var firstWarning = vm.Tags.Select(t => t.LiveWarning).FirstOrDefault(w => !string.IsNullOrEmpty(w));
            string anchorWarning = silent.Count > 0
                ? "Anker " + string.Join(", ", silent.Select(i => "A" + i)) + " sendet seit über " + UwbService.AnchorTimeoutSeconds.ToString("0", CultureInfo.CurrentCulture) + " s keine Daten (aus, Akku leer, außer Reichweite oder verdeckt?)."
                : null;
            string statusLine = anchorWarning ?? (firstWarning != null ? "Hinweis: " + firstWarning : string.Empty);
            if (svc.Running) StatusText.Text = statusLine;

            var head = HeadGrid.SelectedItem as HeadConfig;
            string headStatus = string.Empty;
            if (head != null)
                svc.HeadOutput.Status.TryGetValue(head.Name, out headStatus);
            HeadOutputStatus.Text = headStatus ?? string.Empty;
        }

        private void HeadOutput_MastersChanged() => Dispatcher.BeginInvoke(new Action(async () => await ReloadMastersAsync()));

        private async void EnsureHeadMasters_Click(object sender, RoutedEventArgs e)
        {
            vm.Commit();
            svc.Apply();
            StatusText.Text = "Position-Master werden angelegt und abgeglichen ...";
            await svc.HeadOutput.EnsureAllAsync();
            await ReloadMastersAsync();
        }

        #region Buttons

        private void StartStop_Click(object sender, RoutedEventArgs e)
        {
            if (svc.Running)
            {
                svc.Stop();
            }
            else
            {
                vm.Commit();
                svc.Start();
            }
            UpdateStartButton();
        }

        private void UpdateStartButton() => StartStopBtn.Content = svc.Running ? "Stopp" : "Start";

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            vm.Commit();
            svc.Apply();
            svc.Save();
            StatusText.Text = "Gespeichert: " + UwbConfig.DefaultPath;
        }

        private void RefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts();

        private void RefreshPorts()
        {
            string current = vm.PortName;
            var ports = Core.SerialLineSource.GetPorts();
            PortBox.ItemsSource = ports;
            if (string.IsNullOrWhiteSpace(current) && ports.Length == 1)
                current = ports[0]; // only one port available: preselect it
            PortBox.Text = current;
            vm.PortName = current;
        }

        private void AddAnchor_Click(object sender, RoutedEventArgs e)
        {
            int id = vm.Anchors.Count == 0 ? 0 : vm.Anchors.Max(a => a.Id) + 1;
            vm.Anchors.Add(new AnchorConfig { Id = id });
        }

        private void RemoveAnchor_Click(object sender, RoutedEventArgs e)
        {
            if (AnchorGrid.SelectedItem is AnchorConfig a) vm.Anchors.Remove(a);
        }

        private void AddTag_Click(object sender, RoutedEventArgs e)
        {
            int id = vm.Tags.Count == 0 ? 0 : vm.Tags.Max(t => t.TagId) + 1;
            vm.Tags.Add(new TagRow(new TagConfig { TagId = id }));
        }

        private void RemoveTag_Click(object sender, RoutedEventArgs e)
        {
            if (TagGrid.SelectedItem is TagRow t) vm.Tags.Remove(t);
        }

        private async void ReloadMasters_Click(object sender, RoutedEventArgs e) => await ReloadMastersAsync();

        private bool closed;

        private async System.Threading.Tasks.Task ReloadMastersAsync()
        {
            // right after a start the kernel connection / project may not be ready yet: retry for a while
            List<MasterInfo> list = null;
            for (int attempt = 0; attempt < 8 && !closed; attempt++)
            {
                list = await svc.GetPositionMastersAsync();
                if (list.Count > 0)
                    break;
                StatusText.Text = "Position-Master werden geladen ... (Versuch " + (attempt + 1) + ")";
                await System.Threading.Tasks.Task.Delay(1500);
            }

            if (closed)
                return;
            FillMasterList(list ?? new List<MasterInfo>());
            StatusText.Text = (list == null || list.Count == 0)
                ? "Keine Position-Master gefunden (nicht mit dem Kernel verbunden oder keine angelegt). Über 'Master-Liste neu laden' erneut versuchen."
                : string.Empty;
        }

        /// <summary>Replaces the master list and re-applies the stored selection of every tag.</summary>
        private void FillMasterList(IEnumerable<MasterInfo> masters)
        {
            var items = new List<MasterInfo> { new MasterInfo { Id = string.Empty, Name = "(keiner)" } };
            items.AddRange(masters);

            // keep stored selections visible even if the kernel does not (yet) report that master
            foreach (var row in vm.Tags)
            {
                string id = row.MasterId;
                if (!string.IsNullOrEmpty(id) && items.All(m => m.Id != id))
                    items.Add(new MasterInfo { Id = id, Name = "(nicht gefunden) " + id });
            }

            foreach (var h in vm.Heads)
                if (!string.IsNullOrEmpty(h.MasterId) && items.All(m => m.Id != h.MasterId))
                    items.Add(new MasterInfo { Id = h.MasterId, Name = "(nicht gefunden) " + h.MasterId });

            vm.MasterList.Clear();
            foreach (var m in items) vm.MasterList.Add(m);

            // the ComboBoxes were reset by Clear(); push the stored values into them again
            foreach (var row in vm.Tags) row.NotifyMasterChanged();
            if (HeadGrid.SelectedItem is HeadConfig selectedHead) RefreshHeadDetails(selectedHead);
        }

        private void DockLive_Click(object sender, RoutedEventArgs e)
        {
            string err = UwbGuiPlugin.ShowLiveWindow();
            StatusText.Text = err == null ? "Live-Fenster geöffnet (im DMXControl-Hauptfenster)." : "Live-Fenster: " + err;
        }

        #region Moving heads

        private void AddHead_Click(object sender, RoutedEventArgs e)
        {
            int n = vm.Heads.Count + 1;
            while (vm.Heads.Any(h => h.Name == "Kopf " + n)) n++;
            vm.Heads.Add(new HeadConfig { Name = "Kopf " + n, X = 1 + vm.Heads.Count, Y = 1, Z = 4 });
            HeadGrid.SelectedIndex = vm.Heads.Count - 1;
        }

        private void RemoveHead_Click(object sender, RoutedEventArgs e)
        {
            if (HeadGrid.SelectedItem is HeadConfig h) vm.Heads.Remove(h);
        }

        private void Ref1FromTag_Click(object sender, RoutedEventArgs e) => TakeTagPosition(1);

        private void Ref2FromTag_Click(object sender, RoutedEventArgs e) => TakeTagPosition(2);

        /// <summary>Copies the current tag position into reference point 1 or 2 of the selected head.</summary>
        private void TakeTagPosition(int point)
        {
            if (!(HeadGrid.SelectedItem is HeadConfig h)) return;
            if (!svc.Latest.TryGetValue(h.TagId, out TagState s) || (DateTime.UtcNow - s.Timestamp).TotalSeconds > 2)
            {
                CalibResult.Text = "  Kein aktueller Tag " + h.TagId + " (Tracking gestartet?)";
                return;
            }

            double z = svc.Config.Is3D ? s.Filtered.Z : svc.Config.AimHeight;
            if (point == 1) { h.Ref1X = s.Filtered.X; h.Ref1Y = s.Filtered.Y; h.Ref1Z = z; }
            else { h.Ref2X = s.Filtered.X; h.Ref2Y = s.Filtered.Y; h.Ref2Z = z; }
            RefreshHeadDetails(h);
            CalibResult.Text = "  Punkt " + point + " übernommen. Jetzt Pan/Tilt der Lampe eintragen.";
        }

        private void Calibrate_Click(object sender, RoutedEventArgs e)
        {
            if (!(HeadGrid.SelectedItem is HeadConfig h)) return;

            var cal = Aiming.CalibrateTwoPoints(h, out double err);
            h.PanSign = cal.PanSign;
            h.TiltSign = cal.TiltSign;
            h.PanZero = Math.Round(cal.PanZero, 2);
            h.TiltOffset = Math.Round(cal.TiltOffset, 2);
            RefreshHeadDetails(h);

            CalibResult.Text = err < 2
                ? string.Format(CultureInfo.CurrentCulture, "  Eingelernt. Restfehler am zweiten Punkt: {0:0.0}°", err)
                : string.Format(CultureInfo.CurrentCulture, "  Restfehler {0:0.0}° ist groß: Lampenposition, Punkte und Pan/Tilt-Werte prüfen.", err);
        }

        /// <summary>HeadConfig is a plain class: re-assign it so the detail fields show the new values.</summary>
        private void RefreshHeadDetails(HeadConfig h)
        {
            HeadDetails.DataContext = null;
            HeadDetails.DataContext = h;
        }

        private void ReloadDevices_Click(object sender, RoutedEventArgs e) => FillDeviceList();

        /// <summary>Fills the device picker with the moving heads of the project and re-applies the stored selections.</summary>
        private void FillDeviceList()
        {
            var items = new List<DeviceInfo> { new DeviceInfo { Id = string.Empty, Name = "(keins)" } };
            items.AddRange(UwbService.GetPositionDevices());

            // keep a stored device visible even if the project does not report it (yet)
            foreach (var h in vm.Heads)
                if (!string.IsNullOrEmpty(h.DeviceId) && items.All(d => d.Id != h.DeviceId))
                    items.Add(new DeviceInfo { Id = h.DeviceId, Name = "(nicht gefunden) " + h.DeviceId });

            vm.DeviceList.Clear();
            foreach (var d in items) vm.DeviceList.Add(d);
            if (HeadGrid.SelectedItem is HeadConfig sel) RefreshHeadDetails(sel);
        }

        private void Dock3D_Click(object sender, RoutedEventArgs e)
        {
            string err = UwbGuiPlugin.ShowDockWindow<Uwb3DWindow>();
            StatusText.Text = err == null ? "3D-Fenster geöffnet (im DMXControl-Hauptfenster)." : "3D-Fenster: " + err;
        }

        #endregion

        private void ClearLog_Click(object sender, RoutedEventArgs e) => LogList.Items.Clear();

        #endregion

        #region Unit

        private void SelectUnit()
        {
            foreach (ComboBoxItem it in UnitBox.Items)
                if (Math.Abs(double.Parse((string)it.Tag, CultureInfo.InvariantCulture) - svc.Config.UnitMeters) < 1e-9)
                    UnitBox.SelectedItem = it;
            if (UnitBox.SelectedItem == null) UnitBox.SelectedIndex = 0;
        }

        private void UnitBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (UnitBox.SelectedItem is ComboBoxItem it && vm != null)
                svc.Config.UnitMeters = double.Parse((string)it.Tag, CultureInfo.InvariantCulture);
        }

        #endregion

    }
}
