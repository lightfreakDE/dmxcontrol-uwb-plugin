using System;
using System.Collections.Generic;
using System.Linq;

namespace UwbPlugin
{
    public sealed class UnitChoice
    {
        public double Meters { get; set; }
        public string Name { get; set; }
    }

    /// <summary>Everything that is set once: connection, measurement, behaviour and smoothing.</summary>
    public sealed class SettingsViewModel : UwbViewModelBase
    {
        private readonly UwbService svc;

        public SettingsViewModel(UwbService svc)
        {
            this.svc = svc;
        }

        public IReadOnlyList<UnitChoice> Units { get; } = new[]
        {
            new UnitChoice { Meters = 0.01, Name = "Zentimeter (cm)" },
            new UnitChoice { Meters = 1, Name = "Meter (m)" },
            new UnitChoice { Meters = 0.001, Name = "Millimeter (mm)" }
        };

        public UnitChoice Unit
        {
            get => Units.FirstOrDefault(u => Math.Abs(u.Meters - svc.Config.UnitMeters) < 1e-9) ?? Units[0];
            set
            {
                if (value == null) return;
                svc.Config.UnitMeters = value.Meters;
                InvokePropertyChanged();
            }
        }

        public int BaudRate { get => svc.Config.BaudRate; set { svc.Config.BaudRate = value; InvokePropertyChanged(); } }
        public bool DtrEnable { get => svc.Config.DtrEnable; set { svc.Config.DtrEnable = value; InvokePropertyChanged(); } }
        public bool AutoStart { get => svc.Config.AutoStart; set { svc.Config.AutoStart = value; InvokePropertyChanged(); } }
        public string StartupCommand { get => svc.Config.StartupCommand; set { svc.Config.StartupCommand = value; InvokePropertyChanged(); } }

        public bool Is3D { get => svc.Config.Is3D; set { svc.Config.Is3D = value; InvokePropertyChanged(); } }
        public bool OutsideHold { get => svc.Config.OutsideHold; set { svc.Config.OutsideHold = value; InvokePropertyChanged(); } }

        public double OffsetRangeFloor { get => svc.Config.OffsetRangeFloor; set { svc.Config.OffsetRangeFloor = value; InvokePropertyChanged(); } }
        public double OffsetRangeHeight { get => svc.Config.OffsetRangeHeight; set { svc.Config.OffsetRangeHeight = value; InvokePropertyChanged(); } }
        public double OffsetRangeSmoothing { get => svc.Config.OffsetRangeSmoothing; set { svc.Config.OffsetRangeSmoothing = value; InvokePropertyChanged(); } }

        public double SmoothingTime { get => svc.Config.SmoothingTime; set { svc.Config.SmoothingTime = value; InvokePropertyChanged(); } }
        public double Deadband { get => svc.Config.Deadband; set { svc.Config.Deadband = value; InvokePropertyChanged(); } }
        public double MaxSpeed { get => svc.Config.MaxSpeed; set { svc.Config.MaxSpeed = value; InvokePropertyChanged(); } }
    }
}
