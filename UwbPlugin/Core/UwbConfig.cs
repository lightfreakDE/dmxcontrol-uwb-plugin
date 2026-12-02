using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace UwbPlugin.Core
{
    public class AnchorConfig
    {
        public int Id { get; set; }

        /// <summary>Position in meters.</summary>
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; } = 2.5;
    }

    public class TagConfig
    {
        public int TagId { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>Create a macro for this tag (for executors) and apply its offsets.</summary>
        public bool OffsetMacroEnabled { get; set; }
        public string OffsetMacroId { get; set; } = string.Empty;
    }

    [XmlRoot("UwbConfig")]
    public class UwbConfig
    {
        public string PortName { get; set; } = string.Empty;
        public int BaudRate { get; set; } = 115200;

        /// <summary>Assert DTR when opening the port (needed by boards with native USB).</summary>
        public bool DtrEnable { get; set; } = true;

        /// <summary>Sent once after the port is opened. AT+SETRPT=1 switches the range report of the MaUWB on.</summary>
        public string StartupCommand { get; set; } = "AT+SETRPT=1";

        /// <summary>Meters per unit reported by the devices (0.01 = centimeters).</summary>
        public double UnitMeters { get; set; } = 0.01;

        public bool Is3D { get; set; }

        /// <summary>Tag height above floor in meters (2D mode flattens slanted ranges with it).</summary>
        public double TagHeight { get; set; } = 1.2;

        /// <summary>Follow time in seconds: how long the output needs to settle on a new position (0 = no smoothing).</summary>
        public double SmoothingTime { get; set; } = 0.35;

        /// <summary>Radius in meters in which measurement noise is ignored while the tag stands still.</summary>
        public double Deadband { get; set; } = 0.04;
        public double MaxSpeed { get; set; } = 8.0;

        /// <summary>Area (meters) in which the performers move: see OutsideHold.</summary>
        public double RoomXMin { get; set; } = 0;
        public double RoomXMax { get; set; } = 10;
        public double RoomYMin { get; set; } = 0;
        public double RoomYMax { get; set; } = 8;

        /// <summary>false: a position outside the room is clamped to its edge; true: the last position inside is held.</summary>
        public bool OutsideHold { get; set; }


        public bool Simulation { get; set; }
        public bool AutoStart { get; set; }

        /// <summary>Height in meters the heads aim at in 2D mode (e.g. chest height of the actor).</summary>
        public double AimHeight { get; set; } = 1.5;

        public List<AnchorConfig> Anchors { get; set; } = new List<AnchorConfig>();
        public List<HeadConfig> Heads { get; set; } = new List<HeadConfig>();

        /// <summary>Create one PositionMaster per head automatically and keep its Min/Max in line with the head.</summary>
        public bool AutoCreateHeadMasters { get; set; } = true;

        /// <summary>Largest live offset per tag (plus and minus): floor shift in m, height in m, follow time in s.</summary>
        public double OffsetRangeFloor { get; set; } = 2.0;
        public double OffsetRangeHeight { get; set; } = 1.0;
        public double OffsetRangeSmoothing { get; set; } = 1.0;
        public List<TagConfig> Tags { get; set; } = new List<TagConfig>();

        /// <summary>Largest live offset (plus and minus) for one of the values.</summary>
        public double OffsetLimit(EOffsetValue which) =>
            which == EOffsetValue.Height ? OffsetRangeHeight
            : which == EOffsetValue.Smoothing ? OffsetRangeSmoothing
            : OffsetRangeFloor;

        /// <summary>The area the performers move in.</summary>
        public FloorRect Room() => new FloorRect(RoomXMin, RoomXMax, RoomYMin, RoomYMax);

        /// <summary>The room, extended so that all anchors and heads are inside (for the views).</summary>
        public FloorRect SceneArea()
        {
            var area = Room();
            foreach (var a in Anchors.ToList()) area = area.Include(a.X, a.Y);
            foreach (var h in Heads.ToList()) area = area.Include(h.X, h.Y);
            return area;
        }

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DMXControl-UWB", "uwb-config.xml");

        public static UwbConfig Load(string path = null)
        {
            path = path ?? DefaultPath;
            try
            {
                if (File.Exists(path))
                    using (var fs = File.OpenRead(path))
                    {
                        var config = (UwbConfig)new XmlSerializer(typeof(UwbConfig)).Deserialize(fs);
                        foreach (var head in config.Heads)
                            head.MigrateLegacyPoints(); // files of the first version knew two fixed points
                        return config;
                    }
            }
            catch
            {
                // corrupt file -> start with defaults
            }
            return CreateDefault();
        }

        public void Save(string path = null)
        {
            path = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var fs = File.Create(path))
                new XmlSerializer(typeof(UwbConfig)).Serialize(fs, this);
        }

        /// <summary>Deep copy, used to hand a thread-safe snapshot to the tracker.</summary>
        public UwbConfig Clone()
        {
            using (var ms = new MemoryStream())
            {
                var xs = new XmlSerializer(typeof(UwbConfig));
                xs.Serialize(ms, this);
                ms.Position = 0;
                return (UwbConfig)xs.Deserialize(ms);
            }
        }

        public static UwbConfig CreateDefault()
        {
            var c = new UwbConfig();
            c.Anchors.Add(new AnchorConfig { Id = 0, X = 0, Y = 0 });
            c.Anchors.Add(new AnchorConfig { Id = 1, X = 10, Y = 0 });
            c.Anchors.Add(new AnchorConfig { Id = 2, X = 5, Y = 8 });
            c.Tags.Add(new TagConfig { TagId = 0 });
            return c;
        }
    }
}
