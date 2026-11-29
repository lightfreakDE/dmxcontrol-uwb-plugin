using System;
using System.Linq;
using System.Text;
using System.Threading;

namespace UwbPlugin.Core
{
    /// <summary>Produces the same text lines as the hardware, for testing without devices.</summary>
    public sealed class SimulatorLineSource : LineSource
    {
        private readonly Func<UwbConfig> getConfig;
        private readonly Random rnd = new Random();

        public SimulatorLineSource(Func<UwbConfig> getConfig)
        {
            this.getConfig = getConfig;
        }

        protected override void Run(CancellationToken token)
        {
            Connected = true;
            Report("Simulation läuft");
            var start = DateTime.UtcNow;
            int seq = 0;
            while (!token.IsCancellationRequested)
            {
                var cfg = getConfig();
                double t = (DateTime.UtcNow - start).TotalSeconds;
                var room = cfg.Room();
                double rx = room.Width * 0.4, ry = room.Height * 0.4;

                int idx = 0;
                foreach (var tag in cfg.Tags.Where(x => x.Enabled))
                {
                    double ph = idx * 2.1;
                    double x = room.CenterX + rx * Math.Sin(t * 0.45 + ph);
                    double y = room.CenterY + ry * Math.Sin(t * 0.31 + ph * 1.3);
                    Touch();
                    Emit(BuildLine(cfg, tag.TagId, seq, x, y));
                    idx++;
                }
                seq++;
                token.WaitHandle.WaitOne(50);
            }
            Connected = false;
            Report("Gestoppt");
        }

        private string BuildLine(UwbConfig cfg, int tagId, int seq, double x, double y)
        {
            var anchors = cfg.Anchors.Take(8).ToList();
            var sb = new StringBuilder();
            int mask = 0;
            var r = new string[8];
            var ids = new string[8];
            for (int i = 0; i < 8; i++)
            {
                if (i < anchors.Count)
                {
                    var a = anchors[i];
                    double d = new Point3(x, y, cfg.TagHeight).DistanceTo(new Point3(a.X, a.Y, a.Z));
                    d += (rnd.NextDouble() - 0.5) * 0.06; // +-3 cm noise
                    r[i] = Math.Max(1, (int)Math.Round(d / cfg.UnitMeters)).ToString();
                    ids[i] = a.Id.ToString();
                    mask |= 1 << a.Id;
                }
                else
                {
                    r[i] = "0";
                    ids[i] = "-1";
                }
            }
            sb.Append("AT+RANGE=tid:").Append(tagId)
              .Append(",mask:").Append(mask.ToString("x2"))
              .Append(",seq:").Append(seq)
              .Append(",range:(").Append(string.Join(",", r)).Append(")")
              .Append(",ancid:(").Append(string.Join(",", ids)).Append(")");
            return sb.ToString();
        }
    }
}
