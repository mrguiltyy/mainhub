using System;
using System.Windows;
using System.Windows.Media;
using GuIltyAccountManager.Services;
using GuIltyAccountManager.Views;
using MaterialDesignThemes.Wpf;

namespace GuIltyAccountManager
{
    public partial class App : Application
    {
        private async void App_Startup(object sender, StartupEventArgs e)
        {
            // Prevent WPF from shutting down when the login dialog (the only window
            // open at that point) closes.  We call Shutdown() explicitly from MainWindow.
            Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                // 1. Apply saved theme before any window opens
                var settings = StorageService.LoadSettings();
                ApplyTheme(settings.Theme);

                // 2. Try to restore previous Supabase session silently
                bool restored = await SupabaseAuthService.TryRestoreSessionAsync();

                // 3. If no active session, show login dialog
                if (!restored)
                {
                    var login = new AppLoginDialog();
                    bool? result = login.ShowDialog();

                    // User closed the dialog without choosing Guest — treat as guest
                    if (!SupabaseAuthService.IsLoggedIn && !SupabaseAuthService.IsGuest)
                        SupabaseAuthService.SetGuestMode();
                }

                // 4. Check for updates in background (non-blocking)
                _ = CheckForUpdatesAsync();

                // 5. Open main window
                var main = new MainWindow();
                main.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to start GuIlty Account Manager:\n\n{ex.Message}",
                    "Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Current.Shutdown(1);
            }
        }

        private static async System.Threading.Tasks.Task CheckForUpdatesAsync()
        {
            try
            {
                var info = await UpdaterService.CheckAsync();
                if (info == null) return;

                Current.Dispatcher.Invoke(() =>
                {
                    var dlg = new UpdateDialog(info)
                    {
                        Owner = Current.MainWindow
                    };
                    dlg.ShowDialog();
                });
            }
            catch { }
        }

        public static void ApplyTheme(string themeName)
        {
            var paletteHelper = new PaletteHelper();
            var theme = paletteHelper.GetTheme();

            theme.SetBaseTheme(Theme.Dark);

            switch (themeName)
            {
                case "Dark Red":
                    theme.SetPrimaryColor(Color.FromRgb(220, 38, 38));
                    theme.SetSecondaryColor(Color.FromRgb(239, 68, 68));
                    break;
                case "All Black":
                    theme.SetPrimaryColor(Color.FromRgb(229, 229, 229));
                    theme.SetSecondaryColor(Color.FromRgb(156, 163, 175));
                    break;
                case "Dark Blue":
                    theme.SetPrimaryColor(Color.FromRgb(6, 182, 212));
                    theme.SetSecondaryColor(Color.FromRgb(14, 165, 233));
                    break;
                case "Light Purple":
                    theme.SetBaseTheme(Theme.Light);
                    theme.SetPrimaryColor(Color.FromRgb(124, 58, 237));
                    theme.SetSecondaryColor(Color.FromRgb(139, 92, 246));
                    break;
                default: // Dark Purple
                    theme.SetPrimaryColor(Color.FromRgb(139, 92, 246));
                    theme.SetSecondaryColor(Color.FromRgb(124, 58, 237));
                    break;
            }

            paletteHelper.SetTheme(theme);

            string file = themeName switch
            {
                "Dark Red"     => "DarkRed",
                "All Black"    => "AllBlack",
                "Dark Blue"    => "DarkBlue",
                "Light Purple" => "LightPurple",
                _              => "DarkPurple"
            };

            var dicts = Current.Resources.MergedDictionaries;
            dicts[2] = new ResourceDictionary
            {
                Source = new Uri($"Resources/Themes/{file}.xaml", UriKind.Relative)
            };
        }
    }
}
