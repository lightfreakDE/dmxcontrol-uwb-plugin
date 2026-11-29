using System;
using System.Windows.Controls;

namespace UwbPlugin
{
    public partial class HeadsView : UserControl
    {
        public HeadsView()
        {
            InitializeComponent();
        }

        // devices and masters of the project may have changed since the list was filled
        private void List_Opened(object sender, EventArgs e) => (DataContext as HeadsViewModel)?.ReloadLists();
    }
}
