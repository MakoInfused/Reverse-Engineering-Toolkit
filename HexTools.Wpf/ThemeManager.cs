using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace HexTools.Wpf
{
    public enum AppTheme
    {
        /// <summary>Follows Windows. Always light on Windows 7 and 8.</summary>
        System,
        Light,
        Dark
    }

    /// <summary>
    /// Switches the colours at runtime. To add a theme, copy Themes/Light.xaml, change the colours and list it here.
    /// </summary>
    public static class ThemeManager
    {
        private const string Prefix = "/HexTools.Wpf;component/Themes/";
        private static ResourceDictionary _colors;

        public static AppTheme Theme { get; private set; }
        public static bool IsDark { get; private set; }
        public static event EventHandler Changed;

        static ThemeManager()
        {
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (Theme != AppTheme.System || e.Category != UserPreferenceCategory.General) return;
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(AppTheme.System)));
            };
        }

        public static void Apply(AppTheme theme)
        {
            Theme = theme;
            IsDark = theme == AppTheme.Dark || theme == AppTheme.System && WindowsUsesDark();

            var colors = new ResourceDictionary { Source = new Uri(Prefix + (IsDark ? "Dark" : "Light") + ".xaml", UriKind.Relative) };
            var merged = Application.Current.Resources.MergedDictionaries;
            merged.Add(colors);
            if (_colors != null) merged.Remove(_colors);
            _colors = colors;

            foreach (Window window in Application.Current.Windows) UpdateTitleBar(window);
            Changed?.Invoke(null, EventArgs.Empty);
        }

        private static bool WindowsUsesDark()
        {
            try
            {
                return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light == 0;
            }
            catch (Exception ex) when (ex is SecurityException || ex is System.IO.IOException)
            {
                return false;
            }
        }

        /// <summary>Gives a window the theme colours, including a matching title bar where Windows supports it.</summary>
        public static void Register(Window window)
        {
            window.SetResourceReference(Window.BackgroundProperty, "Hex.Background");
            window.SetResourceReference(Window.ForegroundProperty, "Hex.Text");
            window.UseLayoutRounding = true;
            window.SourceInitialized += (s, e) => UpdateTitleBar(window);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static void UpdateTitleBar(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || Environment.OSVersion.Version.Major < 6) return;
            int dark = IsDark ? 1 : 0;
            try
            {
                // 20 since Windows 10 2004, 19 before that. Older versions return an error, which is fine.
                if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { }
        }
    }
}
