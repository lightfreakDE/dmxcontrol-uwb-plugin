using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using LumosLIB.Kernel.Log;

namespace UwbPlugin
{
    /// <summary>
    /// DMXControl remembers which GUI plugins are enabled in GUIPluginConfig.xml, but it only writes that
    /// file when the program shuts down completely. If DMXControl is closed unclean (or the shutdown does not finish),
    /// the plugin would be disabled again at the next start. This helper keeps the entry for this plugin up to date
    /// at the moment the plugin is started or switched off by the user.
    /// </summary>
    internal static class GuiPluginConfigHelper
    {
        private static readonly ILumosLog log = LumosLogger.getInstance(typeof(GuiPluginConfigHelper));

        private static string ConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DMXControl Projects e.V", "DMXControl", "GUI", "Config", "GUIPluginConfig.xml");

        public static void SetEnabled(string pluginId, bool enabled)
        {
            try
            {
                string path = ConfigPath;
                if (!File.Exists(path))
                    return;

                var doc = XDocument.Load(path);
                var list = doc.Descendants("TreeItem").FirstOrDefault(e => (string)e.Attribute("Name") == "PluginEnabled");
                if (list == null)
                    return;

                string value = enabled ? "True" : "False";
                var attr = list.Elements("Attribute").FirstOrDefault(a => (string)a.Attribute("Name") == pluginId);
                if (attr == null)
                {
                    list.Add(new XElement("Attribute",
                        new XAttribute("Name", pluginId),
                        new XAttribute("Type", "Primitive"),
                        new XAttribute("ValueType", "Boolean"),
                        new XAttribute("Value", value)));
                }
                else if ((string)attr.Attribute("Value") == value)
                {
                    return; // already up to date
                }
                else
                {
                    attr.SetAttributeValue("Value", value);
                }

                doc.Save(path);
                log.Info("UWB: plugin enabled state stored in GUIPluginConfig.xml ({0})", value);
            }
            catch (Exception e)
            {
                log.Warn("UWB: unable to store plugin enabled state: {0}", e.Message);
            }
        }
    }
}
