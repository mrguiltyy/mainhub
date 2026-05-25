using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public class VerifyAccountItem : INotifyPropertyChanged
    {
        public RobloxAccount Account { get; }
        public string DisplayName   => string.IsNullOrEmpty(Account.Alias) ? Account.Username : Account.Alias;
        public string AvatarUrl     => Account.AvatarUrl;
        public string Group         => Account.Group;

        private string _status = "Pending";
        public string Status
        {
            get => _status;
            set { _status = value; OnPropertyChanged(); }
        }

        public VerifyAccountItem(RobloxAccount a) => Account = a;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? p = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public partial class VerifyAccountsDialog : Window
    {
        private readonly RobloxApiService _api = new();
        private readonly ObservableCollection<VerifyAccountItem> _items = new();

        public List<RobloxAccount> InvalidAccounts { get; } = new();

        public VerifyAccountsDialog(IEnumerable<RobloxAccount> accounts)
        {
            InitializeComponent();
            foreach (var a in accounts)
                _items.Add(new VerifyAccountItem(a));
            AccountList.ItemsSource = _items;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_items.Count == 0)
            {
                SummaryText.Text = "No accounts to verify.";
                return;
            }

            VerifyProgress.Maximum    = _items.Count;
            VerifyProgress.Value      = 0;
            VerifyProgress.Visibility = Visibility.Visible;
            SummaryText.Text          = $"Verifying 0 / {_items.Count}…";

            // Run checks concurrently (4 at a time to avoid rate limiting)
            int completed = 0;
            var sem = new System.Threading.SemaphoreSlim(4);

            var tasks = _items.Select(async item =>
            {
                await sem.WaitAsync();
                try
                {
                    Dispatcher.Invoke(() => item.Status = "Checking…");

                    string cookie = EncryptionService.Decrypt(item.Account.EncryptedCookie);
                    bool valid = await _api.IsCookieValidAsync(cookie);

                    Dispatcher.Invoke(() =>
                    {
                        item.Status = valid ? "Valid" : "Invalid";
                        completed++;
                        VerifyProgress.Value = completed;
                        SummaryText.Text = $"Verifying {completed} / {_items.Count}…";
                    });
                }
                catch
                {
                    Dispatcher.Invoke(() =>
                    {
                        item.Status = "Invalid";
                        completed++;
                        VerifyProgress.Value = completed;
                    });
                }
                finally
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(tasks);

            // Build results
            InvalidAccounts.AddRange(_items.Where(i => i.Status == "Invalid").Select(i => i.Account));
            int validCount   = _items.Count(i => i.Status == "Valid");
            int invalidCount = InvalidAccounts.Count;

            VerifyProgress.Visibility = Visibility.Collapsed;

            if (invalidCount == 0)
            {
                SummaryText.Text = $"All {validCount} account(s) are working!";
            }
            else
            {
                SummaryText.Text =
                    $"{validCount} valid  •  {invalidCount} invalid / expired";
                RemoveInvalidBtn.Content    = $"REMOVE {invalidCount} INVALID";
                RemoveInvalidBtn.IsEnabled  = true;
                RemoveInvalidBtn.Visibility = Visibility.Visible;
            }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void RemoveInvalid_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
