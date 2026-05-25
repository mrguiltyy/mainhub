using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class PasswordDialog : Window
    {
        private readonly AppSettings _settings;
        private int _attempts = 0;

        public PasswordDialog(AppSettings settings)
        {
            InitializeComponent();
            _settings = settings;
        }

        private void Unlock_Click(object sender, RoutedEventArgs e) => TryUnlock();
        private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "This will permanently delete all saved accounts and remove the password.\n\n" +
                "There is no way to recover your data after this.\n\nAre you sure?",
                "Reset Everything",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            StorageService.WipeAllData(_settings);
            StorageService.ActiveKey = null;
            DialogResult = true;
        }

        private void PasswordBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) TryUnlock();
        }

        private void TryUnlock()
        {
            string password = PasswordBox.Password;
            if (string.IsNullOrEmpty(password)) return;

            bool valid = PasswordCryptoService.VerifyPassword(
                password, _settings.PasswordSalt, _settings.PasswordVerifier);

            if (valid)
            {
                StorageService.ActiveKey = PasswordCryptoService.DeriveKey(
                    password, _settings.PasswordSalt);
                DialogResult = true;
            }
            else
            {
                _attempts++;
                PasswordBox.Clear();
                ErrorLabel.Visibility = Visibility.Visible;
                ErrorLabel.Text = _attempts >= 3
                    ? $"Incorrect password ({_attempts} attempts). Try again."
                    : "Incorrect password. Try again.";
            }
        }
    }
}
