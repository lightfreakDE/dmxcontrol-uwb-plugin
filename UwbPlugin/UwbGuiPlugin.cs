using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Forms.Integration;
using Lumos.GUI;
using Lumos.GUI.Actions;
using Lumos.GUI.GuiActions;
using Lumos.GUI.Plugin;
using Lumos.GUI.Windows;
using LumosLIB.Kernel.Log;
using WeifenLuo.WinFormsUI.Docking;
using BaseWindowType = Lumos.GUI.BaseWindow.BaseWindow;

namespace UwbPlugin
{
    /// <summary>
    /// GUI plugin: adds a "UWB Tracking" main menu entry that opens the configuration window.
    /// </summary>
    public class UwbGuiPlugin : GuiPluginBase, IActionProvider
    {
        private const string PLUGIN_ID = "{7E2B6D1A-3C54-4F0B-9A71-5D8C2E4B90F3}";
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
            UwbService.Instance.Stop();
            UwbService.Instance.Save();
            base.connectionClosing();
        }

        protected override void startupPlugin()
        {
            var svc = UwbService.Instance;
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
            UwbService.Instance.Stop();
            UwbService.Instance.Save();

            var w = window;
            window = null;
            if (w != null)
            {
                try { w.Dispatcher.Invoke(new Action(w.Close)); }
                catch (Exception e) { log.Warn("UWB: unable to close window: {0}", e.Message); }
            }


            RunOnUi(() =>
            {
                if (FindDockWindow<UwbLiveWindow>() != null) UnregisterDockWindow<UwbLiveWindow>();
                if (FindDockWindow<Uwb3DWindow>() != null) UnregisterDockWindow<Uwb3DWindow>();
            });
        }

        private static void RunOnUi(Action a)
        {
            var form = WindowManager.getInstance().MainFormWindow;
            if (form.IsHandleCreated && form.InvokeRequired)
                form.BeginInvoke(a);
            else
                a();
        }

        private static T FindDockWindow<T>() where T : BaseWindowType =>
            WindowManager.getInstance().GuiWindows.OfType<T>().FirstOrDefault();

        // WinForms docking window: must be created and registered on the GUI thread
        private static void RegisterDockWindow<T>() where T : BaseWindowType, new()
        {
            try
            {
                if (FindDockWindow<T>() == null)
                {
                    WindowManager.getInstance().AddWindow(new T());
                    log.Info("UWB window registered: {0}", typeof(T).Name);
                }
            }
            catch (Exception e)
            {
                log.Error("Unable to register UWB window", e);
            }
        }

        private static void UnregisterDockWindow<T>() where T : BaseWindowType
        {
            var w = FindDockWindow<T>();
            if (w == null) return;
            WindowManager.getInstance().RemoveWindow(w);
            w.Close();
            w.Dispose();
        }

        /// <summary>Opens a dockable UWB window (creates and registers it when needed). Returns an error text or null.</summary>
        public static string ShowDockWindow<T>() where T : BaseWindowType, new()
        {
            try
            {
                string result = null;
                RunOnUi(() =>
                {
                    try
                    {
                        RegisterDockWindow<T>();
                        var w = FindDockWindow<T>();
                        if (w == null)
                            result = "Fenster konnte nicht angelegt werden (siehe LumosGUI.log).";
                        else
                            WindowManager.getInstance().ShowWindow(w, DockState.Document);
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

        public static string ShowLiveWindow() => ShowDockWindow<UwbLiveWindow>();

        private static void ShowLiveWindowMenu() => ShowDockWindow<UwbLiveWindow>();

        private static void Show3DWindowMenu() => ShowDockWindow<Uwb3DWindow>();

        private void OpenWindow()
        {
            if (window == null)
            {
                window = new UwbWindow();
                window.Closed += (s, e) => window = null;
                ElementHost.EnableModelessKeyboardInterop(window);
                window.Show();
            }
            else
            {
                window.Activate();
            }
        }

        #region IActionProvider

        public event EventHandler<EventArgs> ActionsChanged;

        string IActionProvider.ID => PROVIDER_ID;

        public ReadOnlyCollection<CommandLineActionMetadata> CommandLineActions => null;

        public Task<ReadOnlyCollection<ActionItemMetadata>> getActionsAsync()
        {
            var root = new ActionItemMetadata("ActUwbMenu", PROVIDER_ID, "UWB Tracking", null, EActionItemDisplayType.MAIN_MENU, 5000, "Menu", null);
            root.AddDefaultContainers(MainForm.MAIN_MENU_CONTAINER_ID);

            var open = new ActionItemMetadata("ActUwbOpen", PROVIDER_ID, "UWB Tracking Konfiguration...", null, EActionItemDisplayType.MAIN_MENU, 0, "00_Uwb", root, OpenWindow);
            root.AddSubAction(open);

            var live = new ActionItemMetadata("ActUwbLive", PROVIDER_ID, "UWB Live-Ansicht (andockbar)", null, EActionItemDisplayType.MAIN_MENU, 1, "00_Uwb", root, ShowLiveWindowMenu);
            root.AddSubAction(live);

            var view3d = new ActionItemMetadata("ActUwb3D", PROVIDER_ID, "UWB 3D-Ansicht (andockbar)", null, EActionItemDisplayType.MAIN_MENU, 2, "00_Uwb", root, Show3DWindowMenu);
            root.AddSubAction(view3d);

            return Task.FromResult(new ReadOnlyCollection<ActionItemMetadata>(new[] { root }));
        }

        public void ActionInvoked(object sender, ActionItemMetadata meta, EMouseButtons buttons, bool down)
        {
        }

        #endregion
    }
}
