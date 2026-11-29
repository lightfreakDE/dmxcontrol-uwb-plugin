using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace UwbPlugin
{
    /// <summary>The raw lines of the device and a command input.</summary>
    public sealed class LogViewModel : UwbViewModelBase
    {
        private const int MAX_LINES = 200;
        private const int MAX_LINES_PER_REFRESH = 20;

        private readonly UwbService svc;
        private readonly Queue<string> pending = new Queue<string>();
        private string command = string.Empty;
        private bool paused;

        public LogViewModel(UwbService svc)
        {
            this.svc = svc;
            SendCommand = new RelayCommand(Send);
            ClearCommand = new RelayCommand(() => Lines.Clear());
        }

        public ObservableCollection<string> Lines { get; } = new ObservableCollection<string>();

        public string Command { get => command; set => SetProperty(ref command, value); }
        public bool Paused { get => paused; set => SetProperty(ref paused, value); }

        public RelayCommand SendCommand { get; }
        public RelayCommand ClearCommand { get; }

        /// <summary>Called from the reading thread: queued only, <see cref="Refresh"/> shows it.</summary>
        public void Receive(string line)
        {
            lock (pending)
            {
                if (pending.Count < 500)
                    pending.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line);
            }
        }

        /// <summary>Shows the newest queued lines (a fast device would otherwise flood the list).</summary>
        public void Refresh()
        {
            List<string> lines;
            lock (pending)
            {
                lines = pending.ToList();
                pending.Clear();
            }
            if (Paused)
                return;
            foreach (var l in lines.Skip(Math.Max(0, lines.Count - MAX_LINES_PER_REFRESH)))
                Append(l);
        }

        private void Append(string line)
        {
            Lines.Add(line);
            while (Lines.Count > MAX_LINES)
                Lines.RemoveAt(0);
        }

        private void Send()
        {
            string cmd = Command?.Trim();
            if (string.IsNullOrEmpty(cmd)) return;
            bool ok = svc.SendCommand(cmd);
            Append((ok ? ">> " : "(nicht gesendet, keine Verbindung) >> ") + cmd);
            if (ok) Command = string.Empty;
        }
    }
}
