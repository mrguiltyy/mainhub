using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class RefreshCookieDialog : Window
    {
        public string? NewCookie { get; private set; }

        public RefreshCookieDialog(string username)
        {
            InitializeComponent();
            TitleText.Text = $"Cookie expired — {username}";
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void ImportChrome_Click(object sender, RoutedEventArgs e)
        {
            ChromeStatusText.Text = "Reading Chrome cookies…";

            if (CookieImportService.TryImportFromChrome(out string cookie, out string importError))
            {
                NewCookie = cookie;
                ChromeStatusText.Text = "Imported successfully!";
                DialogResult = true;
                Close();
            }
            else
            {
                ChromeStatusText.Text = importError;
            }
        }

        private void OpenBrowser_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://www.roblox.com/login")
                { UseShellExecute = true });
        }

        private void SavePasted_Click(object sender, RoutedEventArgs e)
        {
            string val = CookiePasteBox.Text.Trim();
            if (string.IsNullOrEmpty(val))
            {
                MessageBox.Show("Paste the cookie value first.", "Empty",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            NewCookie    = val;
            DialogResult = true;
            Close();
        }
    }
}
