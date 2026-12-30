using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using UwbPlugin.Core;

namespace UwbPlugin
{
    public enum EConnectionState
    {
        Stopped,
        Error,
        Waiting,
        Ok
    }

    /// <summary>
    /// The configuration window: connection bar, status line and the pages. It edits the live configuration of the
    /// service and refreshes the live values while the window is open.
    /// </summary>
    public sealed class MainViewModel : UwbViewModelBase
    {
        private readonly UwbService svc;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private int tick;
        private long lastLineCount;
        private DateTime lastRateTime = DateTime.UtcNow;
        private double linesPerSecond;
        private DateTime reportedUntil;

        private string[] ports = new string[0];
        private string connectionText = "Gestoppt", connectionDetail = string.Empty, statusText = string.Empty;
        private EConnectionState connectionState;

        public MainViewModel(UwbService svc)
        {
            this.svc = svc;
            Setup = new SetupViewModel(svc, Report);
            Heads = new HeadsViewModel(svc, Report);
            Settings = new SettingsViewModel(svc);
            Log = new LogViewModel(svc);
            Device = new DeviceViewModel(svc);

            StartStopCommand = new RelayCommand(StartStop);
            SaveCommand = new RelayCommand(Save);
            RefreshPortsCommand = new RelayCommand(RefreshPorts);

            RefreshPorts();
            UpdateConnection();

            svc.Tracker.LineReceived += Log.Receive;
            svc.StatusChanged += Service_StatusChanged;
            svc.HeadOutput.MastersChanged += HeadOutput_MastersChanged;
            svc.ZoomOutput.MastersChanged += HeadOutput_MastersChanged;
            timer.Tick += Timer_Tick;
            timer.Start();
        }

        public SetupViewModel Setup { get; }
        public HeadsViewModel Heads { get; }
        public SettingsViewModel Settings { get; }
        public LogViewModel Log { get; }
        public DeviceViewModel Device { get; }

        public string[] Ports { get => ports; private set => SetProperty(ref ports, value); }
        public string PortName { get => svc.Config.PortName; set { svc.Config.PortName = value; InvokePropertyChanged(); } }
        public bool Simulation { get => svc.Config.Simulation; set { svc.Config.Simulation = value; InvokePropertyChanged(); } }
        public string StartStopText => svc.Running ? "Stopp" : "Start";

        /// <summary>The always visible connection indicator in the header.</summary>
        public EConnectionState ConnectionState { get => connectionState; private set => SetProperty(ref connectionState, value); }
        public string ConnectionText { get => connectionText; private set => SetProperty(ref connectionText, value); }
        public string ConnectionDetail { get => connectionDetail; private set => SetProperty(ref connectionDetail, value); }

        /// <summary>Bottom line: warnings and results of actions.</summary>
        public string StatusText { get => statusText; private set => SetProperty(ref statusText, value); }

        public RelayCommand StartStopCommand { get; }
        public RelayCommand SaveCommand { get; }
        public RelayCommand RefreshPortsCommand { get; }

        /// <summary>Stops the refresh and stores the configuration (the window is closed).</summary>
        public void Close()
        {
            timer.Stop();
            svc.Tracker.LineReceived -= Log.Receive;
            svc.StatusChanged -= Service_StatusChanged;
            svc.HeadOutput.MastersChanged -= HeadOutput_MastersChanged;
            svc.ZoomOutput.MastersChanged -= HeadOutput_MastersChanged;
            Commit();
            svc.Apply();
            svc.Save();
        }

        /// <summary>Writes the edited lists back into the configuration (new lists: other threads read the old ones).</summary>
        public void Commit()
        {
            svc.Config.Anchors = Setup.Anchors.Select(a => a.Config).ToList();
            svc.Config.Tags = Setup.Tags.Select(t => t.Config).ToList();
            svc.Config.Heads = Heads.Heads.Select(h => h.Config).ToList();
        }

        /// <summary>Result of an action: stays visible for a few seconds even if there are warnings.</summary>
        private void Report(string text)
        {
            StatusText = text;
            reportedUntil = string.IsNullOrEmpty(text) ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(5);
        }

        private void Service_StatusChanged(string status) => dispatcher.BeginInvoke(new Action(() =>
        {
            StatusText = status;
            InvokePropertyChanged(nameof(StartStopText));
            UpdateConnection();
        }));

        private void HeadOutput_MastersChanged() => dispatcher.BeginInvoke(new Action(Heads.OnAssignmentsChanged));

        private void Timer_Tick(object sender, EventArgs e)
        {
            tick++;
            if (tick % 5 == 0)
            {
                MeasureLineRate();
                // push the edits into the tracker twice per second
                Commit();
                svc.Apply();
                svc.OffsetMacros.Update(); // also while tracking is stopped
            }
            if (tick % 20 == 0)
                Heads.RefreshLists();
            if (tick % 2 == 0)
                UpdateConnection();

            Log.Refresh();
            var silent = Setup.Refresh();
            Heads.Refresh();

            if (svc.Running && DateTime.UtcNow > reportedUntil)
                StatusText = Warning(silent);
        }

        private string Warning(IReadOnlyList<int> silentAnchors)
        {
            if (silentAnchors.Count > 0)
                return "Anker " + string.Join(", ", silentAnchors.Select(i => "A" + i)) + " sendet seit über "
                       + UwbService.AnchorTimeoutSeconds.ToString("0", CultureInfo.CurrentCulture)
                       + " s keine Daten (aus, Akku leer, außer Reichweite oder verdeckt?).";
            var first = Setup.Tags.FirstOrDefault(t => t.HasWarning);
            return first != null ? "Hinweis zu Tag " + first.TagId + ": " + first.Status.Substring(TagRow.WarningMarker.Length) : string.Empty;
        }

        private void MeasureLineRate()
        {
            long n = svc.Source?.LineCount ?? 0;
            double dt = (DateTime.UtcNow - lastRateTime).TotalSeconds;
            if (dt <= 0.1) return;
            linesPerSecond = n >= lastLineCount ? (n - lastLineCount) / dt : 0;
            lastLineCount = n;
            lastRateTime = DateTime.UtcNow;
        }

        private void UpdateConnection()
        {
            var src = svc.Source;
            if (!svc.Running || src == null)
            {
                SetConnection(EConnectionState.Stopped, "Gestoppt", "Auf \"Start\" klicken, um die Verbindung aufzubauen.");
                return;
            }

            if (!src.Connected)
            {
                SetConnection(EConnectionState.Error, "Nicht verbunden", svc.Status);
                return;
            }

            string connected = "Verbunden mit " + (svc.Config.Simulation ? "Simulation" : svc.Config.PortName);
            if (src.LineCount == 0)
            {
                SetConnection(EConnectionState.Waiting, connected, "Warte auf Daten vom Anker ... (noch keine Zeile empfangen)");
                return;
            }

            double age = (DateTime.UtcNow - src.LastDataUtc).TotalSeconds;
            if (age > UwbService.ConnectionTimeoutSeconds)
                SetConnection(EConnectionState.Waiting, connected, string.Format(CultureInfo.CurrentCulture, "Seit {0:0} s keine Daten mehr empfangen", age));
            else
                SetConnection(EConnectionState.Ok, connected, string.Format(CultureInfo.CurrentCulture,
                    "{0:0} Zeilen/s, {1} gesamt, {2} Positionen berechnet, {3} ohne Lösung",
                    linesPerSecond, src.LineCount, svc.Tracker.FramesParsed, svc.Tracker.FramesFailed));
        }

        private void SetConnection(EConnectionState state, string text, string detail)
        {
            ConnectionState = state;
            ConnectionText = text;
            ConnectionDetail = detail;
        }

        private void StartStop()
        {
            if (svc.Running)
            {
                svc.Stop();
            }
            else
            {
                Commit();
                svc.Start();
            }
            InvokePropertyChanged(nameof(StartStopText));
            UpdateConnection();
        }

        private void Save()
        {
            Commit();
            svc.Apply();
            svc.Save();
            Report("Gespeichert: " + UwbConfig.DefaultPath);
        }

        private void RefreshPorts()
        {
            string current = PortName;
            Ports = SerialLineSource.GetPorts();
            if (string.IsNullOrWhiteSpace(current) && Ports.Length == 1)
                current = Ports[0]; // only one port available: preselect it
            PortName = current;
        }
    }
}
