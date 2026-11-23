using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Lumos.GUI;
using Lumos.GUI.BaseWindow;
using LumosLIB.GUI.Windows;

namespace UwbPlugin
{
    /// <summary>Dockable DMXControl window with the 3D view (room, anchors, heads, beams, tags).</summary>
    public class Uwb3DWindow : ToolWindow
    {
        public Uwb3DWindow()
        {
            Text = "UWB 3D";
            TabText = "UWB 3D";
            MainFormMenu = MenuType.Windows;
            ClientSize = new Size(520, 400);

            Controls.Add(new ElementHost
            {
                Dock = DockStyle.Fill,
                Child = new Uwb3DControl()
            });
        }

        public override EMenuGroups MenuGroup => EMenuGroups.Display;
    }
}
