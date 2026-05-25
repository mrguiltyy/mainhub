using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class ConfirmEmailDialog : Window
    {
        private readonly string _email;
        private DateTime _lastResend = DateTime.MinValue;

        public ConfirmEmailDialog(string email)
        {
            _email = email;
            InitializeComponent();
            EmailLabel.Text = email;
        }

        // ── "I've confirmed it" ────────────────────────────────────────────────
        private void Continue_Click(object sender, RoutedEventArgs e)
        {
            // DialogResult = true signals the caller to proceed to login
            DialogResult = true;
            Close();
        }

        // ── Resend confirmation email ──────────────────────────────────────────
        private async void Resend_Click(object sender, RoutedEventArgs e)
        {
            // Rate-limit: 60 seconds between attempts
            if ((DateTime.Now - _lastResend).TotalSeconds < 60)
            {
                var remaining = 60 - (int)(DateTime.Now - _lastResend).TotalSeconds;
                ShowResendStatus($"Please wait {remaining}s before resending.", isError: false);
                return;
            }

            ResendBtn.IsEnabled = false;
            ShowResendStatus("Sending…", isError: false);

            var (ok, error) = await SupabaseAuthService.ResendConfirmationEmailAsync(_email);
            _lastResend = DateTime.Now;

            if (ok)
            {
                ShowResendStatus("✓ Confirmation email sent! Check your inbox (and spam).", isError: false);
                // Re-enable after cooldown
                await System.Threading.Tasks.Task.Delay(60_000);
                ResendBtn.IsEnabled = true;
                ClearResendStatus();
            }
            else
            {
                ShowResendStatus(error ?? "Failed to resend. Try again shortly.", isError: true);
                ResendBtn.IsEnabled = true;
            }
        }

        // ── Open default mail app ──────────────────────────────────────────────
        private void OpenMail_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Opens the system default mail client
                Process.Start(new ProcessStartInfo("mailto:")
                {
                    UseShellExecute = true
                });
            }
            catch { /* Mail client not configured — ignore */ }
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        private void ShowResendStatus(string msg, bool isError)
        {
            ResendStatus.Text       = msg;
            ResendStatus.Foreground = isError
                ? new SolidColorBrush(Color.FromRgb(0xf8, 0x71, 0x71))   // #f87171 red
                : new SolidColorBrush(Color.FromRgb(0x6e, 0xe7, 0xb7));  // #6ee7b7 green
            ResendStatus.Visibility = Visibility.Visible;
        }

        private void ClearResendStatus() => ResendStatus.Visibility = Visibility.Collapsed;

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        }
    }
}
