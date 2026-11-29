using LumosControlsWPF.LumosMessageBox;

namespace UwbPlugin
{
    /// <summary>Questions to the user in the style of DMXControl.</summary>
    internal static class Dialogs
    {
        public static bool Confirm(string question, string title) =>
            LumosMessageBox.ShowYesOrNoDialog(question, title) == true;
    }
}
