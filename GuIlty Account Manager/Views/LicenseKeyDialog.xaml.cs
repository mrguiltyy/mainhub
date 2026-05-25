using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class LicenseKeyDialog : Window
    {
        // Set by caller so we can pre-fill the current key and show deactivate option.
        public string? InitialKey { get; set; }

        // Set to the saved key on successful activation, or empty string on deactivation.
        public string ResultKey { get; private set; } = "";

        public LicenseKeyDialog()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(InitialKey))
                {
                    KeyBox.Text = InitialKey;
                    DeactivateBtn.Visibility = Visibility.Visible;

                    if (LicenseService.IsPro)
                        StatusText.Text = $"Currently active — plan: {LicenseService.Plan}";
                }
            };
        }

        private async void Activate_Click(object sender, RoutedEventArgs e)
        {
            string key = KeyBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                StatusText.Text = "Please enter a license key.";
                return;
            }

            ActivateBtn.IsEnabled = false;
            ActivateBtn.Content   = "Checking…";
            StatusText.Text       = "";

            var (valid, plan, error) = await LicenseService.ValidateAsync(key);

            ActivateBtn.IsEnabled = true;
            ActivateBtn.Content   = "ACTIVATE";

            if (valid)
            {
                ResultKey = key;
                StatusText.Text = $"Activated! Plan: {plan}";
                DialogResult = true;
            }
            else
            {
                StatusText.Text = error ?? "Invalid key. Check your key and try again.";
            }
        }

        private void Deactivate_Click(object sender, RoutedEventArgs e)
        {
            LicenseService.Deactivate();
            ResultKey    = "";
            DialogResult = true;
        }

        private void KeyBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                Activate_Click(sender, new RoutedEventArgs());
        }

        private void Link_Navigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new System.Diagnostics.ProcessStartInfo(
                e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
