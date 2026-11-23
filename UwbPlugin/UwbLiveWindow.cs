using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Lumos.GUI;
using Lumos.GUI.BaseWindow;
using LumosLIB.GUI.Windows;

namespace UwbPlugin
{
    /// <summary>
    /// Dockable DMXControl window that shows the live position of the tags.
    /// It is registered with the WindowManager, so it can be docked like any other DMXControl window
    /// and shows up in the "Windows" menu.
    /// </summary>
    public class UwbLiveWindow : ToolWindow
    {
        public UwbLiveWindow()
        {
            // the docking tab uses TabText, which the base class sets to "ToolWindow"
            Text = "UWB Live";
            TabText = "UWB Live";
            MainFormMenu = MenuType.Windows;
            ClientSize = new Size(420, 340);

            var host = new ElementHost
            {
                Dock = DockStyle.Fill,
                Child = new UwbLiveControl()
            };
            Controls.Add(host);
        }

        public override EMenuGroups MenuGroup => EMenuGroups.Display;

        /// <summary>Used by the docking system when it restores a stored layout.</summary>
        public static UwbLiveWindow GetInstanceFromPersistString(string content)
        {
            var wm = WindowManager.getInstance();
            return wm.GuiWindows.OfType<UwbLiveWindow>().FirstOrDefault() ?? new UwbLiveWindow();
        }
    }
}
