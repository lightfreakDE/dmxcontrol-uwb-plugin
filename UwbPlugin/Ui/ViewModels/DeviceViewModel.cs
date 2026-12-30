using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>Configures a module connected by USB as tag or anchor.</summary>
    public sealed class DeviceViewModel : UwbViewModelBase
    {
        private readonly UwbService svc;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private ModuleSettings current; // as read from the module; null = nothing read yet
        private string[] ports = new string[0];
        private string portName = string.Empty, result = string.Empty, version = string.Empty;
        private int role, id, rate = 1, filter = 1, capacity = 10, slotMs = 10, extendedMode;
        private bool busy;

        public DeviceViewModel(UwbService svc)
        {
            this.svc = svc;
            RefreshPortsCommand = new RelayCommand(RefreshPorts);
            ReadCommand = new AsyncRelayCommand(ReadAsync, () => !busy);
            WriteCommand = new AsyncRelayCommand(WriteAsync, () => !busy && current != null);
            RefreshPorts();
        }

        public ObservableCollection<string> Log { get; } = new ObservableCollection<string>();

        public string[] Ports { get => ports; private set => SetProperty(ref ports, value); }

        public string PortName
        {
            get => portName;
            set
            {
                if (!SetProperty(ref portName, value ?? string.Empty)) return;
                // the values belong to the device that was read: another port has to be read first
                current = null;
                Version = string.Empty;
                WriteCommand?.NotifyCanExecuteChanged();
            }
        }

        public int Role { get => role; set => SetProperty(ref role, value); }
        public int Id { get => id; set => SetProperty(ref id, value); }
        public int Rate { get => rate; set => SetProperty(ref rate, value); }
        public int Filter { get => filter; set => SetProperty(ref filter, value); }
        public int Capacity { get => capacity; set => SetProperty(ref capacity, value); }
        public int SlotMs { get => slotMs; set => SetProperty(ref slotMs, value); }
        public int ExtendedMode { get => extendedMode; set => SetProperty(ref extendedMode, value); }

        public string Version { get => version; private set => SetProperty(ref version, value); }
        public string Result { get => result; private set => SetProperty(ref result, value); }

        public RelayCommand RefreshPortsCommand { get; }
        public AsyncRelayCommand ReadCommand { get; }
        public AsyncRelayCommand WriteCommand { get; }

        private void RefreshPorts()
        {
            string selected = PortName;
            Ports = SerialLineSource.GetPorts();
            PortName = string.IsNullOrEmpty(selected) && Ports.Length == 1 ? Ports[0] : selected;
        }

        private Task ReadAsync() => RunAsync("Lese das Gerät ...", c => c.Read(), s =>
        {
            current = s;
            // an unconfigured module answers -1
            Role = s.Role < 0 ? (int)EModuleRole.Tag : s.Role;
            Id = Math.Max(0, s.Id);
            Rate = s.Rate;
            Filter = s.Filter;
            if (s.Capacity.HasValue)
            {
                Capacity = s.Capacity.Value;
                SlotMs = s.SlotMs;
                ExtendedMode = s.ExtendedMode;
            }
            Version = s.Version;
            Result = "Gelesen: " + Describe(s);
        });

        private Task WriteAsync()
        {
            var before = current;
            var wanted = before.Copy();
            wanted.Role = Role;
            wanted.Id = Id;
            wanted.Rate = Rate;
            wanted.Filter = Filter;
            if (before.Capacity.HasValue)
            {
                wanted.Capacity = Capacity;
                wanted.SlotMs = SlotMs;
                wanted.ExtendedMode = ExtendedMode;
            }

            string problem = wanted.Validate();
            if (problem != null)
            {
                Result = problem;
                return Task.CompletedTask;
            }

            return RunAsync("Schreibe, speichere und starte das Gerät neu ...", c => c.Write(wanted, before), s =>
            {
                current = s;
                Result = "Gespeichert und nach dem Neustart bestätigt: " + Describe(s);
            });
        }

        private static string Describe(ModuleSettings s)
        {
            if (s.Role < 0 || s.Id < 0)
                return "noch nicht konfiguriert";
            return (s.Role == (int)EModuleRole.Anchor ? "Anker " : "Tag ") + s.Id.ToString(CultureInfo.CurrentCulture);
        }

        private async Task RunAsync(string what, Func<ModuleConfigurator, ModuleSettings> action, Action<ModuleSettings> done)
        {
            if (string.IsNullOrWhiteSpace(PortName))
            {
                Result = "Bitte den COM-Port des Geräts wählen.";
                return;
            }
            if (svc.Running && !svc.Config.Simulation && string.Equals(svc.Config.PortName, PortName, StringComparison.OrdinalIgnoreCase))
            {
                Result = PortName + " wird gerade vom Tracking benutzt: zuerst oben \"Stopp\" drücken.";
                return;
            }

            string port = PortName;
            int baud = svc.Config.BaudRate;
            bool dtr = svc.Config.DtrEnable;
            SetBusy(true);
            Log.Clear();
            Result = what;
            try
            {
                var settings = await Task.Run(() =>
                {
                    using (var link = new SerialModuleLink(port, baud, dtr))
                        return action(new ModuleConfigurator(link, line => dispatcher.BeginInvoke(new Action(() => Log.Add(line)))));
                });
                if (port == PortName)
                    done(settings);
            }
            catch (Exception e)
            {
                Result = e is ModuleException ? e.Message : "Fehler an " + port + ": " + e.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            ReadCommand.NotifyCanExecuteChanged();
            WriteCommand.NotifyCanExecuteChanged();
        }
    }
}
