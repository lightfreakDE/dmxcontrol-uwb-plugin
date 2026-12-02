using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumos.GUI.Facade.Master;
using Lumos.GUI.Net;
using Lumos.GUI.Net.gClient;
using LumosProtobuf.Master;
using org.dmxc.lumos.GUI.Master;
using org.dmxc.lumos.Kernel.Master;

namespace UwbPlugin
{
    public sealed class MasterInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>Small helpers around the managers of the DMXControl GUI.</summary>
    internal static class DmxcTools
    {
        /// <summary>
        /// A loaded project always has at least its special masters: without any master the GUI is not connected or
        /// the project is not loaded yet. (A project may well have no macros at all.)
        /// </summary>
        public static bool ProjectReady => MasterManager.getInstance().Masters.Any();

        /// <summary>A freshly created object needs a moment until the GUI knows it.</summary>
        public static async Task<T> WaitForFacadeAsync<T>(Func<Task<T>> get) where T : class
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                var facade = await get().ConfigureAwait(false);
                if (facade != null)
                    return facade;
                await Task.Delay(300).ConfigureAwait(false);
            }
            return null;
        }

        /// <summary>"3 - UWB Kopf 1": number and the name the user sees.</summary>
        public static List<MasterInfo> PositionMasters() =>
            MasterManager.getInstance().PositionMasters
                .OrderBy(m => m.Number)
                .Select(m => new MasterInfo { Id = m.ID, Name = m.Number + " - " + LabelOf(m) })
                .ToList();

        /// <summary>The parameter masters of the project (they carry the zoom).</summary>
        public static List<MasterInfo> ParameterMasters() =>
            MasterManager.getInstance().ParameterMasters
                .OrderBy(m => m.Number)
                .Select(m => new MasterInfo { Id = m.ID, Name = m.Number + " - " + LabelOf(m) })
                .ToList();

        public static string LabelOf(IMasterFacade m) => string.IsNullOrEmpty(m.DisplayName) ? m.Name : m.DisplayName;

        /// <summary>Sets one fader of a master (0..1). False if the kernel did not accept it.</summary>
        public static async Task<bool> SetMasterFaderAsync(string masterId, string fader, double value01)
        {
            var client = GrpcManager.getInstance().LookupService<Master_gClient>();
            return await client.SetMasterValueAsync(new SetMasterValueRequest
            {
                MasterId = masterId,
                Fader = new MasterFaderDescriptor { MasterId = masterId, Name = fader, Absolut = value01 }
            }).ConfigureAwait(false);
        }
    }
}
