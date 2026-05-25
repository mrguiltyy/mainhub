using System.Windows;
using System.Windows.Input;

namespace GuIltyAccountManager.Views
{
    public partial class LoginDialog : Window
    {
        public string? Cookie   { get; private set; }
        public string? Username { get; private set; }

        public LoginDialog()
        {
            InitializeComponent();
            UsernameBox.Focus();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            string username = UsernameBox.Text.Trim();
            string password = PasswordBox.Password;

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowError("Enter both your username and password first.");
                return;
            }

            OpenBrowserLogin(username, password);
        }

        // Keep a separate handler for the old "OPEN BROWSER" button alias
        private void BrowserLogin_Click(object sender, RoutedEventArgs e) =>
            Action_Click(sender, e);

        private void OpenBrowserLogin(string username, string password)
        {
            var dlg = new LoginBrowserDialog(username, password) { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Cookie))
            {
                ShowError("Login cancelled or no session was detected.");
                return;
            }
            Cookie       = dlg.Cookie;
            Username     = username;
            DialogResult = true;
            Close();
        }

        private void ShowError(string msg)
        {
            StatusText.Text       = msg;
            StatusText.Visibility = Visibility.Visible;
        }
    }
}
