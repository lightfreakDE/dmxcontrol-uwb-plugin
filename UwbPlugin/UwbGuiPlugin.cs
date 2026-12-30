using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using Lumos.GUI;
using Lumos.GUI.Actions;
using Lumos.GUI.GuiActions;
using Lumos.GUI.Plugin;
using Lumos.GUI.Windows;
using LumosLIB.Kernel.Log;
using WeifenLuo.WinFormsUI.Docking;

namespace UwbPlugin
{
    /// <summary>
    /// GUI plugin: adds a "UWB Tracking" main menu entry that opens the configuration window and the dockable views.
    /// </summary>
    public class UwbGuiPlugin : GuiPluginBase, IActionProvider
    {
        internal const string PLUGIN_ID = "{7E2B6D1A-3C54-4F0B-9A71-5D8C2E4B90F3}";
        private const string PROVIDER_ID = "UwbTrackingActions";

        private static readonly ILumosLog log = LumosLogger.getInstance<UwbGuiPlugin>();
        private static bool providerRegistered;

        private UwbWindow window;

        public UwbGuiPlugin() : base(PLUGIN_ID, "UWB Tracking (MaUWB)")
        {
        }

        protected override void initializePlugin()
        {
        }

        public override void connectionClosing()
        {
            // no more traffic to the kernel while DMXControl disconnects / shuts down
            StopService();
            base.connectionClosing();
        }

        protected override void startupPlugin()
        {
            var svc = UwbService.Instance;
            svc.TagInput.Sync(svc.Config.Clone(), true);
            if (svc.Config.AutoStart && !svc.Running)
                svc.Start();

            if (!providerRegistered)
            {
                GuiActionManager.getInstance().registerActionProvider(this);
                providerRegistered = true;
            }
            else
            {
                ActionsChanged?.Invoke(this, EventArgs.Empty);
            }
            GuiPluginConfigHelper.SetEnabled(PLUGIN_ID, true);
            log.Info("UWB plugin started (menu provider registered)");
        }

        protected override void shutdownPlugin()
        {
            StopService();

            var w = window;
            window = null;
            if (w != null)
            {
                try { w.Dispatcher.Invoke(new Action(w.Close)); }
                catch (Exception e) { log.Warn("UWB: unable to close window: {0}", e.Message); }
            }

            RunOnUi(() =>
            {
                RemoveDockWindow<UwbLiveWindow>();
                RemoveDockWindow<Uwb3DWindow>();
            });
        }

        private static void StopService()
        {
            var svc = UwbService.Instance;
            svc.Stop();
            svc.OffsetMacros.Clear();
            svc.Save();
        }

        private static void RunOnUi(Action a)
        {
            var form = WindowManager.getInstance().MainFormWindow;
            if (form.IsHandleCreated && form.InvokeRequired)
                form.BeginInvoke(a);
            else
                a();
        }

        private static void RemoveDockWindow<T>() where T : UwbDockWindow
        {
            var w = UwbDockWindow.Existing<T>();
            if (w == null) return;
            WindowManager.getInstance().RemoveWindow(w);
            w.Close();
            w.Dispose();
        }

        /// <summary>
        /// Opens a dockable UWB window (creates and registers it when needed). Returns an error text or null.
        /// Windows are only registered on demand: registering them while the plugin starts breaks the main menu.
        /// </summary>
        public static string ShowDockWindow<T>() where T : UwbDockWindow, new()
        {
            try
            {
                string result = null;
                RunOnUi(() =>
                {
                    try
                    {
                        var wm = WindowManager.getInstance();
                        var w = UwbDockWindow.Existing<T>() ?? new T();
                        if (!wm.GuiWindows.Contains(w))
                            wm.AddWindow(w);
                        wm.ShowWindow(w, DockState.Document);
                    }
                    catch (Exception e)
                    {
                        log.Error("Unable to show UWB window", e);
                        result = e.Message;
                    }
                });
                return result;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        private void OpenWindow()
        {
            if (window != null)
            {
                window.Activate();
                return;
            }

            window = new UwbWindow();
            window.Closed += (s, e) => window = null;
            // stays in front of the DMXControl main window
            new WindowInteropHelper(window).Owner = WindowManager.getInstance().MainFormWindow.Handle;
            ElementHost.EnableModelessKeyboardInterop(window);
            window.Show();
        }

        #region IActionProvider

        public event EventHandler<EventArgs> ActionsChanged;

        string IActionProvider.ID => PROVIDER_ID;

        public ReadOnlyCollection<CommandLineActionMetadata> CommandLineActions => null;

        public Task<ReadOnlyCollection<ActionItemMetadata>> getActionsAsync()
        {
            var root = new ActionItemMetadata("ActUwbMenu", PROVIDER_ID, "UWB Tracking", null, EActionItemDisplayType.MAIN_MENU, 5000, "Menu", null);
            root.AddDefaultContainers(MainForm.MAIN_MENU_CONTAINER_ID);

            void Add(string id, string text, int order, Action action) =>
                root.AddSubAction(new ActionItemMetadata(id, PROVIDER_ID, text, null, EActionItemDisplayType.MAIN_MENU, order, "00_Uwb", root, () => action()));

            Add("ActUwbOpen", "UWB Tracking Konfiguration...", 0, OpenWindow);
            Add("ActUwbLive", "UWB Live-Ansicht (andockbar)", 1, () => ShowDockWindow<UwbLiveWindow>());
            Add("ActUwb3D", "UWB 3D-Ansicht (andockbar)", 2, () => ShowDockWindow<Uwb3DWindow>());

            return Task.FromResult(new ReadOnlyCollection<ActionItemMetadata>(new[] { root }));
        }

        public void ActionInvoked(object sender, ActionItemMetadata meta, EMouseButtons buttons, bool down)
        {
        }

        #endregion
    }
}
