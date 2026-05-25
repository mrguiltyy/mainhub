using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class AppLoginDialog : Window
    {
        private bool _isRegister = false;

        // Tracks the last email used for register, so we can pre-fill after confirm flow
        private string _pendingConfirmEmail = "";

        public AppLoginDialog() => InitializeComponent();

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (EmailBox == null) return;
            _isRegister = RegisterTab.IsChecked == true;
            DisplayNameBox.Visibility = _isRegister ? Visibility.Visible : Visibility.Collapsed;
            ActionBtn.Content         = _isRegister ? "CREATE ACCOUNT" : "SIGN IN";
            ClearStatus();
        }

        private async void Action_Click(object sender, RoutedEventArgs e)
        {
            string email    = EmailBox.Text.Trim();
            string password = PasswordBox.Password;

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ShowError("Please fill in all fields.");
                return;
            }

            SetLoading(true);
            ClearStatus();

            if (_isRegister)
            {
                string displayName = DisplayNameBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                    displayName = email.Split('@')[0];

                var (ok, error) = await SupabaseAuthService.RegisterAsync(email, password, displayName);
                if (ok && error == "confirm_email")
                {
                    SetLoading(false);
                    // Open the dedicated confirm-email dialog
                    var dlg = new ConfirmEmailDialog(email) { Owner = this };
                    bool confirmed = dlg.ShowDialog() == true;

                    // Switch to login tab and pre-fill email whether or not they confirmed
                    _pendingConfirmEmail = email;
                    LoginTab.IsChecked  = true;
                    EmailBox.Text       = email;
                    PasswordBox.Clear();

                    if (confirmed)
                        ShowInfo("Great! Enter your password and sign in.");
                    else
                        ShowInfo("Confirm your email, then sign in here.");

                    return; // SetLoading(false) already called above
                }
                else if (ok)
                {
                    DialogResult = true;
                }
                else
                {
                    ShowError(error ?? "Registration failed.");
                }
            }
            else
            {
                var (ok, error) = await SupabaseAuthService.LoginAsync(email, password);
                if (ok)
                {
                    DialogResult = true;
                    return;
                }

                // Detect unconfirmed email — open the confirm dialog so they can resend
                bool isUnconfirmed = error != null && (
                    error.Contains("Email not confirmed", StringComparison.OrdinalIgnoreCase) ||
                    error.Contains("email_not_confirmed",  StringComparison.OrdinalIgnoreCase) ||
                    error.Contains("not confirmed",        StringComparison.OrdinalIgnoreCase));

                if (isUnconfirmed)
                {
                    SetLoading(false);
                    var dlg = new ConfirmEmailDialog(email) { Owner = this };
                    bool confirmed = dlg.ShowDialog() == true;

                    if (confirmed)
                    {
                        // Try logging in again automatically
                        SetLoading(true);
                        var (ok2, error2) = await SupabaseAuthService.LoginAsync(email, password);
                        if (ok2)
                        {
                            DialogResult = true;
                            return;
                        }
                        ShowError(error2 ?? "Login failed. Please try again.");
                    }
                    else
                    {
                        ShowInfo("Confirm your email first, then sign in.");
                    }
                }
                else
                {
                    ShowError(error ?? "Login failed.");
                }
            }

            SetLoading(false);
        }

        private void Guest_Click(object sender, RoutedEventArgs e)
        {
            SupabaseAuthService.SetGuestMode();
            DialogResult = false;
            Close();
        }

        private void Input_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Action_Click(sender, new RoutedEventArgs());
        }

        private void Password_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Action_Click(sender, new RoutedEventArgs());
        }

        private void SetLoading(bool loading)
        {
            ActionBtn.IsEnabled = !loading;
            EmailBox.IsEnabled  = !loading;
            PasswordBox.IsEnabled = !loading;
            DisplayNameBox.IsEnabled = !loading;
            if (loading)
                ActionBtn.Content = _isRegister ? "Creating…" : "Signing in…";
            else
                ActionBtn.Content = _isRegister ? "CREATE ACCOUNT" : "SIGN IN";
        }

        private void ShowError(string msg)
        {
            StatusText.Text       = msg;
            StatusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
            StatusText.Visibility = Visibility.Visible;
        }

        private void ShowInfo(string msg)
        {
            StatusText.Text       = msg;
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
            StatusText.Visibility = Visibility.Visible;
        }

        private void ClearStatus() => StatusText.Visibility = Visibility.Collapsed;

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Link_Navigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
    }
}
