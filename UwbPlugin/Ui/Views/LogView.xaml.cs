using System.Collections.Specialized;
using System.Windows.Controls;

namespace UwbPlugin
{
    public partial class LogView : UserControl
    {
        public LogView()
        {
            InitializeComponent();
            // keep the newest line visible
            ((INotifyCollectionChanged)List.Items).CollectionChanged += (s, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Add && List.Items.Count > 0)
                    List.ScrollIntoView(List.Items[List.Items.Count - 1]);
            };
        }
    }
}
