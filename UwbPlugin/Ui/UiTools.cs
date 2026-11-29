using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using LumosControlsWPF.Base;

namespace UwbPlugin
{
    /// <summary>Base class of the view models (the notification base class of the DMXControl WPF views).</summary>
    public abstract class UwbViewModelBase : BasePropertyNotification
    {
        protected override void OnDispose()
        {
        }
    }

    /// <summary>
    /// Numbers in input fields: shown in the format of the system, entered with comma or dot. (The WPF default
    /// would read "1.5" as 15 on a German system, or refuse the comma, depending on the language setting.)
    /// </summary>
    public sealed class NumberConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double d ? d.ToString("0.###", CultureInfo.CurrentCulture) : value?.ToString();

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            TryParse(value as string, out double d) ? d : DependencyProperty.UnsetValue;

        public static bool TryParse(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                   && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    /// <summary>Colors that identify tags and heads in all views.</summary>
    public static class Palette
    {
        private static readonly Color[] Tags =
        {
            Colors.OrangeRed, Colors.DodgerBlue, Colors.MediumSeaGreen, Colors.DarkOrange, Colors.MediumOrchid, Colors.Teal
        };

        private static readonly Color[] Heads =
        {
            Colors.DarkGoldenrod, Color.FromRgb(199, 84, 199), Color.FromRgb(0, 150, 170), Color.FromRgb(70, 150, 55), Color.FromRgb(220, 100, 90), Color.FromRgb(0, 145, 215)
        };

        public static Color Tag(int tagId) => Tags[Math.Abs(tagId) % Tags.Length];

        /// <param name="index">Position of the head in the configuration.</param>
        public static Color Head(int index) => Heads[Math.Abs(index) % Heads.Length];

        /// <summary>A brush of the DMXControl theme, or the fallback outside of DMXControl.</summary>
        public static Brush ThemeBrush(this FrameworkElement element, string key, Brush fallback) =>
            element.TryFindResource(key) as Brush ?? fallback;

        /// <summary>A color of the DMXControl theme as brush.</summary>
        public static Brush ThemeColor(this FrameworkElement element, string key, Color fallback) =>
            new SolidColorBrush(element.TryFindResource(key) is Color found ? found : fallback);
    }
}
