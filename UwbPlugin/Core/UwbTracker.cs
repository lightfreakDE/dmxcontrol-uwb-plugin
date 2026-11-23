using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UwbPlugin.Core
{
    public sealed class TagDiag
    {
        public string Ranges { get; set; }

        /// <summary>Anchor id -> distance in meters of the last frame.</summary>
        public IDictionary<int, double> RangesMeters { get; set; }
        public string Warning { get; set; }
        public DateTime Time { get; set; }

        /// <summary>Measurement sets per second for this tag (smoothed).</summary>
        public double RateHz { get; set; }
    }

    public sealed class TagState
    {
        public int TagId { get; set; }
        public Point3 Raw { get; set; }
        public Point3 Filtered { get; set; }
        public double RmsError { get; set; }
        public int AnchorsUsed { get; set; }

        /// <summary>Normalized 0..1 values (0.5 = room center) ready for the PositionMaster Pan/Tilt faders.</summary>
        public double Pan { get; set; }
        public double Tilt { get; set; }
        public DateTime Timestamp { get; set; }
    }

    /// <summary>Turns text lines from the anchor into filtered, mapped tag positions.</summary>
    public sealed class UwbTracker
    {
        private readonly ConcurrentDictionary<int, TagFilter> filters = new ConcurrentDictionary<int, TagFilter>();
        private UwbConfig config = UwbConfig.CreateDefault();

        public event Action<TagState> TagUpdated;
        public event Action<string> LineReceived;

        private readonly ConcurrentDictionary<int, (DateTime last, double rate)> rates = new ConcurrentDictionary<int, (DateTime, double)>();

        /// <summary>Anchor id -> time of its last valid range (UTC).</summary>
        public readonly ConcurrentDictionary<int, DateTime> AnchorLastSeen = new ConcurrentDictionary<int, DateTime>();

        public readonly ConcurrentDictionary<int, TagDiag> Diagnostics = new ConcurrentDictionary<int, TagDiag>();

        public long FramesParsed;
        public long FramesFailed;

        public void Configure(UwbConfig cfg)
        {
            config = cfg ?? UwbConfig.CreateDefault();
            foreach (var f in filters.Values)
            {
                f.Deadband = config.Deadband;
                f.MaxSpeed = config.MaxSpeed;
            }
        }

        public void ResetFilters()
        {
            filters.Clear();
            rates.Clear();
            AnchorLastSeen.Clear();
        }

        public void ProcessLine(string line)
        {
            LineReceived?.Invoke(line);
            if (!RangeParser.TryParse(line, out RangeFrame frame))
                return;
            ProcessFrame(frame, DateTime.UtcNow);
        }

        public bool ProcessFrame(RangeFrame frame, DateTime now)
        {
            var cfg = config;
            foreach (int anchorId in frame.Ranges.Keys)
                AnchorLastSeen[anchorId] = now;
            var tagCfg = cfg.Tags.FirstOrDefault(t => t.TagId == frame.TagId);
            if (tagCfg != null && !tagCfg.Enabled)
                return false;

            var meters = frame.Ranges.ToDictionary(k => k.Key, k => k.Value * cfg.UnitMeters);
            var anchors = cfg.Anchors.Select(a => new AnchorPosition { Id = a.Id, X = a.X, Y = a.Y, Z = a.Z }).ToList();

            double rateHz = 0;
            if (rates.TryGetValue(frame.TagId, out var prev) && (now - prev.last).TotalSeconds > 0.001)
            {
                double inst = 1.0 / (now - prev.last).TotalSeconds;
                rateHz = prev.rate <= 0 ? inst : prev.rate * 0.8 + inst * 0.2;
            }
            rates[frame.TagId] = (now, rateHz);

            bool solved = Solver.TrySolve(meters, anchors, cfg.Is3D, cfg.TagHeight, out Point3 raw, out double rms);
            string warning = Diagnose(cfg, meters, anchors, solved, rms);
            bool outside = solved && IsOutsideRoom(cfg, raw);
            if (outside)
            {
                warning = string.Format(CultureInfo.CurrentCulture, "Tag ausserhalb des Raumbereichs ({0:0.0} / {1:0.0} m): {2}",
                    raw.X, raw.Y, cfg.OutsideHold ? "letzte Position wird gehalten." : "Wert wird am Rand des Raumbereichs begrenzt.");
                if (cfg.OutsideHold)
                    solved = false; // keep the last position, do not count as a failed measurement
            }
            Diagnostics[frame.TagId] = new TagDiag
            {
                RangesMeters = new Dictionary<int, double>(meters),
                Ranges = string.Join("  ", meters.OrderBy(m => m.Key).Select(m => "A" + m.Key + " " + m.Value.ToString("0.00", CultureInfo.InvariantCulture) + " m")),
                Warning = warning,
                Time = now,
                RateHz = rateHz
            };
            if (!solved)
            {
                if (!outside)
                    FramesFailed++;
                return false;
            }
            FramesParsed++;

            var filter = filters.GetOrAdd(frame.TagId, _ => new TagFilter { Deadband = cfg.Deadband, MaxSpeed = cfg.MaxSpeed });
            Point3 filtered = filter.Update(raw, now);
            Map(cfg, filtered, out double pan, out double tilt);

            TagUpdated?.Invoke(new TagState
            {
                TagId = frame.TagId,
                Raw = raw,
                Filtered = filtered,
                RmsError = rms,
                AnchorsUsed = meters.Count(m => anchors.Any(a => a.Id == m.Key)),
                Pan = pan,
                Tilt = tilt,
                Timestamp = now
            });
            return true;
        }

        /// <summary>Human readable reason why a result is missing or unreliable (null = fine).</summary>
        private static string Diagnose(UwbConfig cfg, IDictionary<int, double> meters, IList<AnchorPosition> anchors, bool solved, double rms)
        {
            var known = anchors.Where(a => meters.ContainsKey(a.Id)).ToList();
            var unknownIds = meters.Keys.Where(id => anchors.All(a => a.Id != id)).OrderBy(id => id).ToList();
            int needed = cfg.Is3D ? 4 : 3;

            if (known.Count < needed)
            {
                string s = $"Nur {known.Count} bekannte Anker mit Messwert, benötigt: {needed}.";
                if (unknownIds.Count > 0)
                    s += " Nicht konfiguriert: A" + string.Join(", A", unknownIds) + ".";
                return s;
            }

            if (!cfg.Is3D)
            {
                var bad = known.Where(a => meters[a.Id] < Math.Abs(cfg.TagHeight - a.Z) - Solver.HeightTolerance).ToList();
                if (bad.Count > 0)
                {
                    var a = bad[0];
                    return $"Distanz zu A{a.Id} ({meters[a.Id]:0.00} m) ist kleiner als die Höhendifferenz ({Math.Abs(cfg.TagHeight - a.Z):0.00} m): Anker-Z und Tag-Höhe prüfen.";
                }
            }

            if (!solved)
                return "Keine Lösung: Anker liegen auf einer Linie oder Positionen sind identisch.";
            var hint = RangeHint(meters, anchors);
            if (hint != null)
                return hint;
            if (rms > 0.3)
                return $"Messung passt nicht zu den Ankerpositionen (Fehler {rms * 100:0} cm): Positionen und Einheit prüfen.";
            return null;
        }

        /// <summary>True when the position lies outside the room rectangle that is mapped onto the master.</summary>
        private static bool IsOutsideRoom(UwbConfig cfg, Point3 p)
        {
            double xmin = Math.Min(cfg.RoomXMin, cfg.RoomXMax), xmax = Math.Max(cfg.RoomXMin, cfg.RoomXMax);
            double ymin = Math.Min(cfg.RoomYMin, cfg.RoomYMax), ymax = Math.Max(cfg.RoomYMin, cfg.RoomYMax);
            return p.X < xmin || p.X > xmax || p.Y < ymin || p.Y > ymax;
        }

        /// <summary>Hint text when measured distances are far bigger than the anchor spacing (null = plausible).</summary>
        private static string RangeHint(IDictionary<int, double> meters, IList<AnchorPosition> anchors)
        {
            var known = anchors.Where(a => meters.ContainsKey(a.Id)).ToList();
            if (known.Count < 2) return null;
            double spacing = 0;
            for (int i = 0; i < known.Count; i++)
                for (int j = i + 1; j < known.Count; j++)
                    spacing = Math.Max(spacing, Math.Sqrt(Math.Pow(known[i].X - known[j].X, 2) + Math.Pow(known[i].Y - known[j].Y, 2)));
            double maxRange = known.Max(a => meters[a.Id]);
            if (spacing > 0.1 && maxRange > 2.0 * spacing + 1)
                return string.Format(CultureInfo.CurrentCulture, "Gemessene Distanzen (bis {0:0.0} m) sind viel groesser als der Abstand der Anker (max. {1:0.0} m): Stimmen Einheit, Anker-IDs und Ankerpositionen? Ist der Tag wirklich so weit weg?", maxRange, spacing);
            return null;
        }

        /// <summary>Maps a room position (meters) to PositionMaster fader values 0..1.</summary>
        public static void Map(UwbConfig cfg, Point3 p, out double pan, out double tilt)
        {
            double nx = Norm(p.X, cfg.RoomXMin, cfg.RoomXMax);
            double ny = Norm(p.Y, cfg.RoomYMin, cfg.RoomYMax);
            if (cfg.InvertX) nx = 1 - nx;
            if (cfg.InvertY) ny = 1 - ny;
            pan = cfg.SwapXY ? ny : nx;
            tilt = cfg.SwapXY ? nx : ny;
        }

        private static double Norm(double v, double min, double max)
        {
            double span = max - min;
            if (Math.Abs(span) < 1e-9) return 0.5;
            return Math.Min(1, Math.Max(0, (v - min) / span));
        }
    }
}
