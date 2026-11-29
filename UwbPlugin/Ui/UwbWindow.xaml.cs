using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace UwbPlugin
{
    /// <summary>The configuration window. All logic is in the view models.</summary>
    public partial class UwbWindow : Window
    {
        private readonly MainViewModel viewModel;

        public UwbWindow()
        {
            InitializeComponent();
            Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag); // for StringFormat bindings
            viewModel = new MainViewModel(UwbService.Instance);
            DataContext = viewModel;
            Loaded += (s, e) => viewModel.Heads.ReloadLists();
            Closed += (s, e) => viewModel.Close();
        }
    }
}
