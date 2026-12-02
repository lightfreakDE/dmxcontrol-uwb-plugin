using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>One anchor in the table: configuration plus the live measurement.</summary>
    public sealed class AnchorRow : UwbViewModelBase
    {
        private string liveDistance = "-";
        private bool isMissing;

        public AnchorConfig Config { get; }

        public AnchorRow(AnchorConfig config)
        {
            Config = config;
        }

        public int Id { get => Config.Id; set { Config.Id = value; InvokePropertyChanged(); } }
        public double X { get => Config.X; set { Config.X = value; InvokePropertyChanged(); } }
        public double Y { get => Config.Y; set { Config.Y = value; InvokePropertyChanged(); } }
        public double Z { get => Config.Z; set { Config.Z = value; InvokePropertyChanged(); } }

        public string LiveDistance { get => liveDistance; set => SetProperty(ref liveDistance, value); }

        /// <summary>true while the anchor delivers no ranges.</summary>
        public bool IsMissing { get => isMissing; set => SetProperty(ref isMissing, value); }
    }

    /// <summary>One tag in the table: configuration plus live values.</summary>
    public sealed class TagRow : UwbViewModelBase
    {
        private string liveX = "-", liveY = "-", liveError = "-", liveRate = "-", status = string.Empty;
        private bool hasWarning;

        /// <summary>Marks warnings in the status text (readable in the light and the dark theme, unlike a colored text).</summary>
        public const string WarningMarker = "⚠ ";

        public TagConfig Config { get; }

        public TagRow(TagConfig config)
        {
            Config = config;
        }

        public int TagId { get => Config.TagId; set { Config.TagId = value; InvokePropertyChanged(); } }
        public bool Enabled { get => Config.Enabled; set { Config.Enabled = value; InvokePropertyChanged(); } }
        public bool OffsetMacroEnabled { get => Config.OffsetMacroEnabled; set { Config.OffsetMacroEnabled = value; InvokePropertyChanged(); } }

        public string LiveX { get => liveX; private set => SetProperty(ref liveX, value); }
        public string LiveY { get => liveY; private set => SetProperty(ref liveY, value); }
        public string LiveError { get => liveError; private set => SetProperty(ref liveError, value); }
        public string LiveRate { get => liveRate; private set => SetProperty(ref liveRate, value); }

        /// <summary>Warning of the measurement or macro, otherwise the offsets in use.</summary>
        public string Status { get => status; private set => SetProperty(ref status, value); }
        public bool HasWarning { get => hasWarning; private set => SetProperty(ref hasWarning, value); }

        public void Update(TagState state, TagDiag diag, TagOffset offset, string macroProblem)
        {
            var now = DateTime.UtcNow;
            var ci = CultureInfo.CurrentCulture;
            bool diagFresh = diag != null && (now - diag.Time).TotalSeconds <= TagState.ShowForSeconds;
            LiveRate = diagFresh && diag.RateHz > 0 ? diag.RateHz.ToString("0.0", ci) : "-";

            bool visible = state != null && state.IsVisible(now);
            LiveX = visible ? state.Filtered.X.ToString("0.00", ci) : "-";
            LiveY = visible ? state.Filtered.Y.ToString("0.00", ci) : "-";
            LiveError = visible ? (state.RmsError * 100).ToString("0.0", ci) : "-";

            string warning = diagFresh ? diag.Warning : null;
            if (string.IsNullOrEmpty(warning) && OffsetMacroEnabled)
                warning = macroProblem;
            HasWarning = !string.IsNullOrEmpty(warning);

            if (HasWarning)
                Status = WarningMarker + warning;
            else if (OffsetMacroEnabled)
                Status = string.Format(ci, "Offset X {0:0.00} m · Y {1:0.00} m · Höhe {2:0.00} m · Nachlauf {3:0.00} s", offset.X, offset.Y, offset.Z, offset.Smoothing);
            else
                Status = visible ? "OK" : string.Empty;
        }
    }

    /// <summary>A moving head: all configuration values with change notification for the detail fields.</summary>
    public sealed class HeadRow : UwbViewModelBase
    {
        public HeadConfig Config { get; }

        public HeadRow(HeadConfig config)
        {
            Config = config;
        }

        public string Name { get => Config.Name; set { Config.Name = value; Changed(); } }
        public bool Enabled { get => Config.Enabled; set { Config.Enabled = value; Changed(); } }
        public int TagId { get => Config.TagId; set { Config.TagId = value; Changed(); } }
        public bool DriveMaster { get => Config.DriveMaster; set { Config.DriveMaster = value; Changed(); } }

        public double X { get => Config.X; set { Config.X = value; Changed(); } }
        public double Y { get => Config.Y; set { Config.Y = value; Changed(); } }
        public double Z { get => Config.Z; set { Config.Z = value; Changed(); } }
        public bool Standing { get => Config.Standing; set { Config.Standing = value; Changed(); } }

        // HeadConfig ignores null: a ComboBox writes it while its list is replaced
        public string DeviceId { get => Config.DeviceId; set { Config.DeviceId = value; Changed(); } }
        public string MasterId { get => Config.MasterId; set { Config.MasterId = value; Changed(); } }

        public double PanMin { get => Config.PanMin; set { Config.PanMin = value; Changed(); } }
        public double PanMax { get => Config.PanMax; set { Config.PanMax = value; Changed(); } }
        public double TiltMin { get => Config.TiltMin; set { Config.TiltMin = value; Changed(); } }
        public double TiltMax { get => Config.TiltMax; set { Config.TiltMax = value; Changed(); } }

        public double OffsetPan { get => Config.OffsetPan; set { Config.OffsetPan = value; Changed(); } }
        public double OffsetTilt { get => Config.OffsetTilt; set { Config.OffsetTilt = value; Changed(); } }

        public int PanSign { get => Config.PanSign; set { Config.PanSign = value < 0 ? -1 : 1; Changed(); } }
        public int TiltSign { get => Config.TiltSign; set { Config.TiltSign = value < 0 ? -1 : 1; Changed(); } }
        public double PanZero { get => Config.PanZero; set { Config.PanZero = value; Changed(); } }
        public double TiltOffset { get => Config.TiltOffset; set { Config.TiltOffset = value; Changed(); } }

        public double Ref1X { get => Config.Ref1X; set { Config.Ref1X = value; Changed(); } }
        public double Ref1Y { get => Config.Ref1Y; set { Config.Ref1Y = value; Changed(); } }
        public double Ref1Z { get => Config.Ref1Z; set { Config.Ref1Z = value; Changed(); } }
        public double Ref1Pan { get => Config.Ref1Pan; set { Config.Ref1Pan = value; Changed(); } }
        public double Ref1Tilt { get => Config.Ref1Tilt; set { Config.Ref1Tilt = value; Changed(); } }
        public double Ref2X { get => Config.Ref2X; set { Config.Ref2X = value; Changed(); } }
        public double Ref2Y { get => Config.Ref2Y; set { Config.Ref2Y = value; Changed(); } }
        public double Ref2Z { get => Config.Ref2Z; set { Config.Ref2Z = value; Changed(); } }
        public double Ref2Pan { get => Config.Ref2Pan; set { Config.Ref2Pan = value; Changed(); } }
        public double Ref2Tilt { get => Config.Ref2Tilt; set { Config.Ref2Tilt = value; Changed(); } }

        /// <summary>The configuration was changed from outside (calibration, master assignment, device range).</summary>
        public void Refresh() => InvokePropertyChanged(string.Empty);

        private void Changed([CallerMemberName] string property = null) => InvokePropertyChanged(property);
    }
}
