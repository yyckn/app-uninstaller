using System;
using System.Windows;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace LightUninstall
{
    internal static class FrameworkTheme
    {
        private static ResourceDictionary? palette;

        internal static void UpdateAccent(bool dark)
        {
            var current = palette;
            if (current == null) return;
            try
            {
                var settings = new UISettings();
                void Update(string key, UIColorType shade)
                {
                    var accent = settings.GetColorValue(shade);
                    var color = Color.FromRgb(accent.R, accent.G, accent.B);
                    if (current[key] is SolidColorBrush existing && existing.Color == color) return;
                    var brush = new SolidColorBrush(color);
                    brush.Freeze();
                    current[key] = brush;
                }
                Update("AccentFillColorDefaultBrush", dark ? UIColorType.AccentLight2 : UIColorType.AccentDark1);
                Update("AccentTextFillColorPrimaryBrush", dark ? UIColorType.AccentLight3 : UIColorType.AccentDark2);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or TypeLoadException or NotSupportedException)
            {
                // Keep the default Fluent blue if Windows cannot provide an accent palette.
            }
        }

        internal static void Apply(bool dark)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            if (palette == null)
            {
                string assembly = typeof(FrameworkTheme).Assembly.GetName().Name;
                var styles = new ResourceDictionary
                {
                    Source = new Uri("/" + assembly + ";component/FrameworkTheme.xaml", UriKind.Relative)
                };
                var window = new Style(typeof(MainWindow));
                window.Setters.Add(new Setter(Window.BackgroundProperty,
                    new DynamicResourceExtension("WindowBackgroundBrush")));
                styles.Add(typeof(MainWindow), window);
                dictionaries.Add(styles);
            }

            // Keep control templates alive when Windows changes its colour preference.
            var colors = new ResourceDictionary();
            void Add(string key, string light, string night)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
                brush.Freeze();
                colors.Add(key, brush);
            }

            Add("WindowBackgroundBrush", "#F3F3F3", "#202020");
            Add("LayerFillColorDefaultBrush", "#F9F9F9", "#2C2C2C");
            Add("CardBackgroundFillColorDefaultBrush", "#B3FFFFFF", "#0DFFFFFF");
            Add("CardStrokeColorDefaultBrush", "#0F000000", "#19000000");
            Add("DividerStrokeColorDefaultBrush", "#14000000", "#15FFFFFF");
            Add("ControlFillColorDefaultBrush", "#B3FFFFFF", "#0FFFFFFF");
            Add("ControlFillColorSecondaryBrush", "#80FFFFFF", "#15FFFFFF");
            Add("ControlStrokeColorDefaultBrush", "#19000000", "#17FFFFFF");
            Add("SubtleFillColorSecondaryBrush", "#09000000", "#0FFFFFFF");
            Add("SubtleFillColorTertiaryBrush", "#06000000", "#0AFFFFFF");
            Add("PopupBackgroundBrush", "#FCFCFC", "#363636");
            Add("FocusStrokeColorOuterBrush", "#E4000000", "#FFFFFF");
            Add("AccentFillColorDefaultBrush", "#0067C0", "#60CDFF");
            Add("AccentTextFillColorPrimaryBrush", "#003E92", "#99EBFF");
            Add("TextFillColorPrimaryBrush", "#E4000000", "#FFFFFF");
            Add("TextFillColorSecondaryBrush", "#9E000000", "#C8FFFFFF");
            Add("TextFillColorDisabledBrush", "#5C000000", "#5DFFFFFF");
            Add("TextOnAccentFillColorPrimaryBrush", "#FFFFFF", "#000000");
            Add("SystemFillColorCriticalBrush", "#C42B1C", "#FF99A4");
            if (palette == null)
                dictionaries.Add(colors);
            else
                dictionaries[dictionaries.IndexOf(palette)] = colors;
            palette = colors;
            UpdateAccent(dark);
        }
    }
}
