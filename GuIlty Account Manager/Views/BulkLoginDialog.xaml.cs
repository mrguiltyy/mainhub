using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class BulkLoginDialog : Window
    {
        private readonly RobloxApiService _api = new();
        private readonly string?          _captchaApiKey;
        private readonly string?          _captchaApiUrl;
        public List<RobloxAccount> AddedAccounts { get; } = new();

        public BulkLoginDialog(string? captchaApiKey = null, string? captchaApiUrl = null)
        {
            InitializeComponent();
            _captchaApiKey = captchaApiKey;
            _captchaApiUrl = captchaApiUrl;

            if (!string.IsNullOrWhiteSpace(captchaApiKey))
                CaptchaToggleRow.Visibility = Visibility.Visible;
        }

        private async void ImportFromBrowser_Click(object sender, RoutedEventArgs e)
        {
            ImportFromBrowserBtn.IsEnabled = false;
            ImportFromBrowserBtn.Content   = "Scanning…";

            List<(string Browser, string Profile, string Username, string Password)> found;
            try
            {
                found = await Task.Run(() => CookieImportService.ScanSavedCredentials());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Scan failed: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                ImportFromBrowserBtn.IsEnabled = true;
                ImportFromBrowserBtn.Content   = "IMPORT FROM BROWSER";
                return;
            }

            ImportFromBrowserBtn.IsEnabled = true;
            ImportFromBrowserBtn.Content   = "IMPORT FROM BROWSER";

            if (found.Count == 0)
            {
                MessageBox.Show(
                    "No saved Roblox credentials found in any browser.\n\n" +
                    "Make sure you have saved your Roblox username and password in Chrome, Edge, Brave, or Opera.",
                    "Nothing found", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sb = new StringBuilder();
            foreach (var (_, _, username, password) in found)
                sb.AppendLine($"{username}:{password}");

            CredBox.Text = sb.ToString().Trim();
            ProgressText.Text = $"Loaded {found.Count} saved credential(s) from browser.";
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            // Parse lines into (username, password) pairs
            var pairs = CredBox.Text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith('#'))
                .Select(ParseLine)
                .Where(p => p.HasValue)
                .Select(p => p!.Value)
                .ToList();

            if (pairs.Count == 0)
            {
                MessageBox.Show(
                    "No valid entries found.\n\nFormat: username:password (one per line).",
                    "Nothing to import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ImportBtn.IsEnabled       = false;
            ImportProgress.Visibility = Visibility.Visible;
            ImportProgress.Maximum    = pairs.Count;
            ImportProgress.Value      = 0;

            bool hasCaptchaSolver = !string.IsNullOrWhiteSpace(_captchaApiKey) &&
                                    !string.IsNullOrWhiteSpace(_captchaApiUrl) &&
                                    UseCaptchaToggle.IsChecked == true;

            int added = 0, failed = 0, skipped2fa = 0, skippedCaptcha = 0;

            for (int i = 0; i < pairs.Count; i++)
            {
                var (username, password) = pairs[i];
                ProgressText.Text =
                    $"Processing {i + 1}/{pairs.Count}: {username}…  " +
                    $"{added} added, {failed + skipped2fa + skippedCaptcha} skipped";
                ImportProgress.Value = i;

                try
                {
                    var result = await _api.LoginAsync(username, password, _captchaApiKey, _captchaApiUrl);

                    if (result.Status == LoginStatus.CaptchaRequired && hasCaptchaSolver)
                    {
                        ProgressText.Text =
                            $"Processing {i + 1}/{pairs.Count}: {username} — solving captcha…";
                    }

                    switch (result.Status)
                    {
                        case LoginStatus.Success:
                        {
                            string cookie = result.Cookie!;
                            var (userId, uname, displayName, avatarUrl) =
                                await _api.GetAccountInfoAsync(cookie);

                            var acct = new RobloxAccount
                            {
                                Username        = uname,
                                DisplayName     = displayName,
                                UserId          = userId,
                                AvatarUrl       = avatarUrl,
                                EncryptedCookie = EncryptionService.Encrypt(cookie)
                            };

                            _ = Task.Run(async () =>
                            {
                                acct.Robux = await _api.GetRobuxAsync(cookie);
                            });

                            AddedAccounts.Add(acct);
                            added++;
                            break;
                        }

                        case LoginStatus.TwoFactorRequired:
                            skipped2fa++;
                            break;

                        case LoginStatus.CaptchaRequired:
                            skippedCaptcha++;
                            break;

                        default:
                            failed++;
                            break;
                    }
                }
                catch
                {
                    failed++;
                }
            }

            ImportProgress.Value = pairs.Count;

            var summary = new System.Text.StringBuilder();
            summary.Append($"Done! {added} added");
            if (failed         > 0) summary.Append($", {failed} wrong credentials");
            if (skipped2fa     > 0) summary.Append($", {skipped2fa} need 2FA (add manually)");
            if (skippedCaptcha > 0) summary.Append(hasCaptchaSolver
                ? $", {skippedCaptcha} captcha failed (check API balance)"
                : $", {skippedCaptcha} blocked by captcha (add API key in Settings)");
            summary.Append('.');
            ProgressText.Text = summary.ToString();

            if (added > 0)
            {
                await Task.Delay(900);
                DialogResult = true;
                Close();
            }
            else
            {
                ImportBtn.IsEnabled = true;
            }
        }

        private static (string username, string password)? ParseLine(string line)
        {
            // Try colon separator first, then space
            int sep = line.IndexOf(':');
            if (sep > 0)
            {
                string u = line[..sep].Trim();
                string p = line[(sep + 1)..].Trim();
                if (!string.IsNullOrEmpty(u) && !string.IsNullOrEmpty(p))
                    return (u, p);
            }
            else
            {
                int sp = line.IndexOf(' ');
                if (sp > 0)
                {
                    string u = line[..sp].Trim();
                    string p = line[(sp + 1)..].Trim();
                    if (!string.IsNullOrEmpty(u) && !string.IsNullOrEmpty(p))
                        return (u, p);
                }
            }
            return null;
        }
    }
}
