using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public enum PasswordDialogMode { Set, Change, Remove }

    public partial class SetPasswordDialog : Window
    {
        private readonly AppSettings _settings;
        private readonly PasswordDialogMode _mode;

        public SetPasswordDialog(AppSettings settings, PasswordDialogMode mode)
        {
            InitializeComponent();
            _settings = settings;
            _mode = mode;

            switch (mode)
            {
                case PasswordDialogMode.Change:
                    TitleLabel.Text = "Change Password";
                    ConfirmBtn.Content = "CHANGE PASSWORD";
                    CurrentPasswordBox.Visibility = Visibility.Visible;
                    break;
                case PasswordDialogMode.Remove:
                    TitleLabel.Text = "Remove Password";
                    ConfirmBtn.Content = "REMOVE PASSWORD";
                    CurrentPasswordBox.Visibility = Visibility.Visible;
                    NewPasswordBox.Visibility = Visibility.Collapsed;
                    ConfirmPasswordBox.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e) => DragMove();
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            ErrorLabel.Visibility = Visibility.Collapsed;

            // Verify current password when changing or removing
            if (_mode is PasswordDialogMode.Change or PasswordDialogMode.Remove)
            {
                if (!PasswordCryptoService.VerifyPassword(
                    CurrentPasswordBox.Password, _settings.PasswordSalt, _settings.PasswordVerifier))
                {
                    ShowError("Current password is incorrect.");
                    return;
                }
            }

            if (_mode == PasswordDialogMode.Remove)
            {
                // Re-encrypt accounts as plaintext, clear password settings
                byte[] oldKey = PasswordCryptoService.DeriveKey(
                    CurrentPasswordBox.Password, _settings.PasswordSalt);
                StorageService.ReEncryptAccounts(oldKey, newKey: null);
                StorageService.ActiveKey = null;
                _settings.PasswordEnabled = false;
                _settings.PasswordSalt = "";
                _settings.PasswordVerifier = "";
                StorageService.SaveSettings(_settings);
                DialogResult = true;
                return;
            }

            // Validate new password
            string newPw = NewPasswordBox.Password;
            if (newPw.Length < 6)  { ShowError("Password must be at least 6 characters."); return; }
            if (newPw != ConfirmPasswordBox.Password) { ShowError("Passwords do not match."); return; }

            byte[]? oldKeyForChange = _mode == PasswordDialogMode.Change
                ? PasswordCryptoService.DeriveKey(CurrentPasswordBox.Password, _settings.PasswordSalt)
                : StorageService.ActiveKey; // Set mode: active key may be null (no prior password)

            string newSalt     = PasswordCryptoService.GenerateSalt();
            byte[] newKey      = PasswordCryptoService.DeriveKey(newPw, newSalt);
            string newVerifier = PasswordCryptoService.CreateVerifier(newPw, newSalt);

            StorageService.ReEncryptAccounts(oldKeyForChange, newKey);
            StorageService.ActiveKey = newKey;

            _settings.PasswordEnabled  = true;
            _settings.PasswordSalt     = newSalt;
            _settings.PasswordVerifier = newVerifier;
            StorageService.SaveSettings(_settings);
            DialogResult = true;
        }

        private void ShowError(string msg)
        {
            ErrorLabel.Text = msg;
            ErrorLabel.Visibility = Visibility.Visible;
        }
    }
}
