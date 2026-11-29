using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Lumos.GUI;
using Lumos.GUI.BaseWindow;
using LumosLIB.GUI.Windows;
using Size = System.Drawing.Size;

namespace UwbPlugin
{
    /// <summary>
    /// A dockable DMXControl window around a WPF view. It is registered with the WindowManager, so it can be docked
    /// like any other DMXControl window and shows up in the "Windows" menu. The class names are part of stored
    /// window layouts.
    /// </summary>
    public abstract class UwbDockWindow : ToolWindow
    {
        protected UwbDockWindow(string title, Size size, UIElement view)
        {
            // the docking tab uses TabText, which the base class sets to "ToolWindow"
            Text = title;
            TabText = title;
            MainFormMenu = MenuType.Windows;
            ClientSize = size;
            Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = view });
        }

        public override EMenuGroups MenuGroup => EMenuGroups.Display;

        /// <summary>The window of this kind that is registered or open (e.g. restored from a layout), or null.</summary>
        public static T Existing<T>() where T : UwbDockWindow
        {
            var wm = WindowManager.getInstance();
            return wm.GuiWindows.OfType<T>().FirstOrDefault() ?? wm.OpenGuiWindows.OfType<T>().FirstOrDefault(w => !w.IsDisposed);
        }
    }

    /// <summary>Top view of the room with the tags.</summary>
    public sealed class UwbLiveWindow : UwbDockWindow
    {
        public UwbLiveWindow() : base("UWB Live", new Size(420, 340), new UwbLiveControl())
        {
        }

        /// <summary>Used by the docking system when it restores a stored layout.</summary>
        public static UwbLiveWindow GetInstanceFromPersistString(string content) => Existing<UwbLiveWindow>() ?? new UwbLiveWindow();
    }

    /// <summary>3D view of the room with anchors, heads, beams and tags.</summary>
    public sealed class Uwb3DWindow : UwbDockWindow
    {
        public Uwb3DWindow() : base("UWB 3D", new Size(520, 400), new Uwb3DControl())
        {
        }

        /// <summary>Used by the docking system when it restores a stored layout.</summary>
        public static Uwb3DWindow GetInstanceFromPersistString(string content) => Existing<Uwb3DWindow>() ?? new Uwb3DWindow();
    }
}
