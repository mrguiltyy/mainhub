using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class BulkAddDialog : Window
    {
        private readonly RobloxApiService _api = new();
        public List<RobloxAccount> AddedAccounts { get; } = new();

        public BulkAddDialog()
        {
            InitializeComponent();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            var lines = CookieBox.Text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => RobloxApiService.NormalizeCookie(l))
                .Where(l => !string.IsNullOrEmpty(l))
                .Distinct()
                .ToList();

            if (lines.Count == 0)
            {
                MessageBox.Show("Paste at least one cookie first.", "Nothing to import",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ImportBtn.IsEnabled    = false;
            ImportProgress.Visibility = Visibility.Visible;
            ImportProgress.Maximum  = lines.Count;
            ImportProgress.Value    = 0;

            int added = 0, failed = 0;

            for (int i = 0; i < lines.Count; i++)
            {
                string cookie = lines[i];
                ProgressText.Text = $"Processing {i + 1}/{lines.Count}… {added} added, {failed} failed";
                ImportProgress.Value = i;

                try
                {
                    var (userId, username, displayName, avatarUrl) =
                        await _api.GetAccountInfoAsync(cookie);

                    var acct = new RobloxAccount
                    {
                        Username        = username,
                        DisplayName     = displayName,
                        UserId          = userId,
                        AvatarUrl       = avatarUrl,
                        EncryptedCookie = EncryptionService.Encrypt(cookie)
                    };

                    // fetch Robux in fire-and-forget; caller can save again after
                    _ = Task.Run(async () =>
                    {
                        long robux = await _api.GetRobuxAsync(cookie);
                        acct.Robux = robux;
                    });

                    AddedAccounts.Add(acct);
                    added++;
                }
                catch
                {
                    failed++;
                }
            }

            ImportProgress.Value = lines.Count;
            ProgressText.Text = $"Done! {added} added, {failed} invalid/failed.";

            if (added > 0)
            {
                await Task.Delay(800);
                DialogResult = true;
                Close();
            }
            else
            {
                ImportBtn.IsEnabled = true;
            }
        }
    }
}
