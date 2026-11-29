using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumos.GUI.Device;
using LumosLIB.Kernel.Log;
using org.dmxc.lumos.Kernel.DeviceProperties;
using org.dmxc.lumos.Kernel.PropertyType;
using UwbPlugin.Core;

namespace UwbPlugin
{
    public sealed class DeviceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    public sealed class ActualPosition
    {
        public double Pan { get; set; }
        public double Tilt { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>
    /// The real pan/tilt of the moving heads as DMXControl outputs it. The device properties offer no change event
    /// for it, so it is queried, but only while a view shows it.
    /// </summary>
    public sealed class DevicePositions
    {
        private static readonly ILumosLog log = LumosLogger.getInstance<DevicePositions>();

        private readonly Func<UwbConfig> getConfig;
        private readonly object sync = new object();
        private int consumers;
        private CancellationTokenSource cts;

        public DevicePositions(Func<UwbConfig> getConfig)
        {
            this.getConfig = getConfig;
        }

        /// <summary>Per head name: the last read position (degrees as DMXControl shows them).</summary>
        public ConcurrentDictionary<string, ActualPosition> Actual { get; } = new ConcurrentDictionary<string, ActualPosition>();

        /// <summary>Views that show the real head positions call this while they are visible.</summary>
        public void Acquire()
        {
            lock (sync)
            {
                if (++consumers != 1) return;
                cts = new CancellationTokenSource();
                var token = cts.Token;
                Task.Run(() => PollAsync(token), token);
            }
        }

        public void Release()
        {
            lock (sync)
            {
                if (consumers > 0 && --consumers == 0)
                {
                    cts?.Cancel();
                    cts = null;
                }
            }
        }

        /// <summary>Current output pan/tilt of a device, or null when unavailable (not connected, no position property).</summary>
        public static async Task<Position> ReadAsync(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return null;
            var dev = await DeviceManager.getInstance().GetDeviceByID(deviceId).ConfigureAwait(false);
            var prop = dev?.GUIProperties.FirstOrDefault(p => p.PropertyType == EPropertyType.Position);
            if (prop == null) return null;
            return await prop.CurrentOutputValue().ConfigureAwait(false) as Position;
        }

        /// <summary>Devices of the project that have a position property (moving heads).</summary>
        public static List<DeviceInfo> PositionDevices()
        {
            try
            {
                return DeviceManager.getInstance().Devices
                    .Where(d => d.GUIProperties.Any(p => p.PropertyType == EPropertyType.Position))
                    .OrderBy(d => d.Number)
                    .Select(d => new DeviceInfo { Id = d.ID, Name = d.Number + " - " + d.Name })
                    .ToList();
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to list devices: {0}", e.Message);
                return new List<DeviceInfo>();
            }
        }

        private async Task PollAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    foreach (var h in getConfig().Heads.ToList())
                    {
                        if (!h.Enabled || string.IsNullOrEmpty(h.DeviceId)) continue;
                        var pos = await ReadAsync(h.DeviceId).ConfigureAwait(false);
                        if (pos != null)
                            Actual[h.Name] = new ActualPosition { Pan = pos.Pan, Tilt = pos.Tilt, Time = DateTime.UtcNow };
                    }
                }
                catch (Exception e)
                {
                    log.Debug("UWB: reading head positions failed: {0}", e.Message);
                }
                token.WaitHandle.WaitOne(150);
            }
        }
    }
}
