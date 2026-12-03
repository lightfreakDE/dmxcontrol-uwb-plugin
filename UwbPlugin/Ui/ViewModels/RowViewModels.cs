using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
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

    /// <summary>One calibration point: the position of the tag and the pan/tilt of the head there.</summary>
    public sealed class PointRow : UwbViewModelBase
    {
        private string number = string.Empty, error = string.Empty;

        public CalibrationPoint Point { get; }

        public PointRow(CalibrationPoint point)
        {
            Point = point;
        }

        public double X { get => Point.X; set { Point.X = value; InvokePropertyChanged(); } }
        public double Y { get => Point.Y; set { Point.Y = value; InvokePropertyChanged(); } }
        public double Z { get => Point.Z; set { Point.Z = value; InvokePropertyChanged(); } }
        public double Pan { get => Point.Pan; set { Point.Pan = value; InvokePropertyChanged(); } }
        public double Tilt { get => Point.Tilt; set { Point.Tilt = value; InvokePropertyChanged(); } }

        /// <summary>Position in the list (display only).</summary>
        public string Number { get => number; set => SetProperty(ref number, value); }

        /// <summary>Error of the last calibration at this point in degrees (display only).</summary>
        public string Error { get => error; set => SetProperty(ref error, value); }
    }

    /// <summary>A moving head: all configuration values with change notification for the detail fields.</summary>
    public sealed class HeadRow : UwbViewModelBase
    {
        public HeadConfig Config { get; }

        /// <summary>The calibration points of the head, as rows (kept in step with the list of the configuration).</summary>
        public ObservableCollection<PointRow> Points { get; }

        public HeadRow(HeadConfig config)
        {
            Config = config;
            Points = new ObservableCollection<PointRow>(config.Points.Select(p => new PointRow(p)));
            Renumber();
        }

        public string Name { get => Config.Name; set { Config.Name = value; Changed(); } }
        public bool Enabled { get => Config.Enabled; set { Config.Enabled = value; Changed(); } }
        /// <summary>Tag of the configuration: applies until the input assignment chooses another one.</summary>
        public int TagId { get => Config.TagId; set { Config.TagId = value; Changed(); } }

        private int activeTag;

        /// <summary>The tag the head follows right now (-1 = none); refreshed by the window timer.</summary>
        public string ActiveTag => activeTag < 0 ? "-" : activeTag.ToString(System.Globalization.CultureInfo.CurrentCulture);

        public void SetActiveTag(int tag)
        {
            if (tag == activeTag) return;
            activeTag = tag;
            InvokePropertyChanged(nameof(ActiveTag));
        }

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

        public bool ZoomEnabled { get => Config.ZoomEnabled; set { Config.ZoomEnabled = value; Changed(); } }
        public double SpotDiameter { get => Config.SpotDiameter; set { Config.SpotDiameter = value; Changed(); } }
        public double ZoomMin { get => Config.ZoomMin; set { Config.ZoomMin = value; Changed(); } }
        public double ZoomMax { get => Config.ZoomMax; set { Config.ZoomMax = value; Changed(); } }
        public string ZoomMasterId { get => Config.ZoomMasterId; set { Config.ZoomMasterId = value; Changed(); } }

        public double OffsetPan { get => Config.OffsetPan; set { Config.OffsetPan = value; Changed(); } }
        public double OffsetTilt { get => Config.OffsetTilt; set { Config.OffsetTilt = value; Changed(); } }

        public int PanSign { get => Config.PanSign; set { Config.PanSign = value < 0 ? -1 : 1; Changed(); } }
        public int TiltSign { get => Config.TiltSign; set { Config.TiltSign = value < 0 ? -1 : 1; Changed(); } }
        public double PanZero { get => Config.PanZero; set { Config.PanZero = value; Changed(); } }
        public double TiltOffset { get => Config.TiltOffset; set { Config.TiltOffset = value; Changed(); } }
        public double PanScale { get => Config.PanScale; set { Config.PanScale = value; Changed(); } }
        public double TiltScale { get => Config.TiltScale; set { Config.TiltScale = value; Changed(); } }
        public double MountTiltX { get => Config.MountTiltX; set { Config.MountTiltX = value; Changed(); } }
        public double MountTiltY { get => Config.MountTiltY; set { Config.MountTiltY = value; Changed(); } }

        /// <summary>Adds a point. The list of the configuration is replaced, not changed: other threads may read the old one.</summary>
        public PointRow AddPoint(CalibrationPoint point)
        {
            var row = new PointRow(point);
            Points.Add(row);
            Config.Points = Config.Points.Concat(new[] { point }).ToList();
            Renumber();
            return row;
        }

        public void RemovePoint(PointRow row)
        {
            Points.Remove(row);
            Config.Points = Config.Points.Where(p => !ReferenceEquals(p, row.Point)).ToList();
            Renumber();
        }

        public void ClearPoints()
        {
            Points.Clear();
            Config.Points = new System.Collections.Generic.List<CalibrationPoint>();
        }

        private void Renumber()
        {
            for (int i = 0; i < Points.Count; i++)
                Points[i].Number = (i + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The configuration was changed from outside (calibration, master assignment, device range).</summary>
        public void Refresh() => InvokePropertyChanged(string.Empty);

        private void Changed([CallerMemberName] string property = null) => InvokePropertyChanged(property);
    }
}
