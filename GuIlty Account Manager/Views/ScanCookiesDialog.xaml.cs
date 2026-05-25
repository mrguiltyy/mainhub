using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public class ScannedAccountViewModel : INotifyPropertyChanged
    {
        public string Cookie        { get; }
        public string BrowserLabel  { get; }
        public string ProfileLabel  { get; }

        private bool _isSelected = true;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }

        private string _displayName = "Resolving…";
        public string DisplayName
        {
            get => _displayName;
            set { _displayName = value; OnPropertyChanged(); }
        }

        private string _avatarUrl = "";
        public string AvatarUrl
        {
            get => _avatarUrl;
            set { _avatarUrl = value; OnPropertyChanged(); }
        }

        private string _statusTag = "loading";
        public string StatusTag
        {
            get => _statusTag;
            set { _statusTag = value; OnPropertyChanged(); }
        }

        private string _statusLabel = "…";
        public string StatusLabel
        {
            get => _statusLabel;
            set { _statusLabel = value; OnPropertyChanged(); }
        }

        // Whether this account is already in the manager
        public bool AlreadyExists { get; set; }

        public ScannedAccountViewModel(string cookie, string browser, string profile)
        {
            Cookie       = cookie;
            BrowserLabel = browser;
            ProfileLabel = profile;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? p = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public partial class ScanCookiesDialog : Window
    {
        private readonly RobloxApiService _api = new();
        private readonly HashSet<long>    _existingUserIds;
        private readonly ObservableCollection<ScannedAccountViewModel> _items = new();

        // Accounts ready to import (populated on Import click)
        public List<RobloxAccount> NewAccounts { get; } = new();

        public ScanCookiesDialog(IEnumerable<RobloxAccount> existingAccounts)
        {
            InitializeComponent();
            _existingUserIds = new HashSet<long>(existingAccounts.Select(a => a.UserId));
            ResultsList.ItemsSource = _items;
            _items.CollectionChanged += (_, _) => RefreshImportButton();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Run the scan on a background thread so the UI stays responsive
            List<(string Browser, string Profile, string Cookie)> found;
            try
            {
                found = await Task.Run(() => CookieImportService.ScanAllCookies());
            }
            catch (Exception ex)
            {
                ScanStatusText.Text = $"Scan failed: {ex.Message}";
                ScanProgress.IsIndeterminate = false;
                return;
            }

            ScanProgress.IsIndeterminate = false;
            ScanProgress.Value = 100;

            if (found.Count == 0)
            {
                ScanStatusText.Text = "No Roblox cookies found on this PC.";
                CountText.Text = "0 found";
                return;
            }

            ScanStatusText.Text = $"Found {found.Count} cookie(s). Resolving accounts…";
            ScanProgress.IsIndeterminate = true;

            // Build view-model items immediately (so the list shows up)
            foreach (var (browser, profile, cookie) in found)
                _items.Add(new ScannedAccountViewModel(cookie, browser, profile));

            CountText.Text = $"{found.Count} found";

            // Resolve account info in parallel (4 at a time)
            int resolved = 0;
            var sem = new SemaphoreSlim(4);

            var tasks = _items.Select(async item =>
            {
                await sem.WaitAsync();
                try
                {
                    var (userId, username, displayName, avatarUrl) =
                        await _api.GetAccountInfoAsync(item.Cookie);

                    bool exists = _existingUserIds.Contains(userId);

                    Dispatcher.Invoke(() =>
                    {
                        item.DisplayName  = string.IsNullOrEmpty(displayName) ? username : displayName;
                        item.AvatarUrl    = avatarUrl;
                        item.AlreadyExists = exists;
                        item.StatusTag    = exists ? "exists" : "new";
                        item.StatusLabel  = exists ? "Already added" : "New";
                        item.IsSelected   = !exists; // auto-deselect already-added ones
                        resolved++;
                        ScanStatusText.Text = $"Resolved {resolved} / {_items.Count}…";
                        RefreshImportButton();
                    });
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    string reason = msg.Contains("401") || msg.Contains("Unauthorized") ? "Cookie expired"
                                  : msg.Contains("403") ? "403 — bad cookie or blocked"
                                  : msg.Contains("429") ? "Rate limited — try again"
                                  : msg.Contains("500") ? "Roblox server error"
                                  : msg.Contains("format") || msg.Contains("invalid") ? "Cookie has bad characters"
                                  : msg.Length > 80 ? msg[..80] : msg;
                    Dispatcher.Invoke(() =>
                    {
                        item.DisplayName = $"[{item.BrowserLabel}] {reason}";
                        item.StatusTag   = "exists";
                        item.StatusLabel = "Failed";
                        item.IsSelected  = false;
                        resolved++;
                        SummaryText.Text = $"Error: {reason}";
                        RefreshImportButton();
                    });
                }
                finally
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(tasks);

            ScanProgress.IsIndeterminate = false;
            ScanningPanel.Visibility = Visibility.Collapsed;

            int newCount    = _items.Count(i => i.StatusTag == "new");
            int existsCount = _items.Count(i => i.StatusTag == "exists");
            SummaryText.Text = $"{newCount} new  ·  {existsCount} already in manager";

            RefreshImportButton();
        }

        private void RefreshImportButton()
        {
            int selected = _items.Count(i => i.IsSelected && i.StatusTag == "new");
            ImportBtn.IsEnabled = selected > 0;
            ImportBtn.Content   = selected > 0 ? $"IMPORT {selected} SELECTED" : "IMPORT SELECTED";

            // Keep select-all checkbox in sync
            int newItems = _items.Count(i => i.StatusTag == "new");
            if (newItems == 0)
            {
                SelectAllCheck.IsChecked = false;
            }
            else
            {
                bool allSelected = _items.Where(i => i.StatusTag == "new").All(i => i.IsSelected);
                bool noneSelected = _items.Where(i => i.StatusTag == "new").All(i => !i.IsSelected);
                SelectAllCheck.IsChecked = allSelected ? true : noneSelected ? false : null;
            }
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            bool check = SelectAllCheck.IsChecked == true;
            foreach (var item in _items.Where(i => i.StatusTag == "new"))
                item.IsSelected = check;
            RefreshImportButton();
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            var toImport = _items
                .Where(i => i.IsSelected && i.StatusTag == "new")
                .ToList();

            if (toImport.Count == 0) return;

            ImportBtn.IsEnabled = false;
            ImportBtn.Content   = "Importing…";
            SummaryText.Text    = $"Importing {toImport.Count} account(s)…";

            int ok = 0, fail = 0;
            var sem = new SemaphoreSlim(4);

            var tasks = toImport.Select(async item =>
            {
                await sem.WaitAsync();
                try
                {
                    var (userId, username, displayName, avatarUrl) =
                        await _api.GetAccountInfoAsync(item.Cookie);

                    var acct = new RobloxAccount
                    {
                        Username        = username,
                        DisplayName     = displayName,
                        UserId          = userId,
                        AvatarUrl       = avatarUrl,
                        EncryptedCookie = EncryptionService.Encrypt(item.Cookie)
                    };

                    Dispatcher.Invoke(() =>
                    {
                        NewAccounts.Add(acct);
                        item.StatusTag   = "exists";
                        item.StatusLabel = "Imported";
                        item.IsSelected  = false;
                        ok++;
                        SummaryText.Text = $"Imported {ok} / {toImport.Count}…";
                    });
                }
                catch
                {
                    Dispatcher.Invoke(() =>
                    {
                        item.StatusLabel = "Failed";
                        fail++;
                    });
                }
                finally
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(tasks);

            SummaryText.Text = fail == 0
                ? $"Successfully imported {ok} account(s)."
                : $"Imported {ok}  ·  {fail} failed.";

            if (NewAccounts.Count > 0)
                DialogResult = true;

            RefreshImportButton();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
