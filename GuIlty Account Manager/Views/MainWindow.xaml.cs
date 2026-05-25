// ═══════════════════════════════════════════════════════════════════════════════
//  GuIlty Account Manager
//  Website : https://guiltyhub.lol
//  Discord : https://discord.gg/Z3vNjHKF3w
//
//  This project is 100% open-source!
//  We honestly don't care if you skid or rip the code — go ahead and use it!
//  All we ask is that you support us by joining our Discord community!
// ═══════════════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;
using MaterialDesignThemes.Wpf;
using Newtonsoft.Json.Linq;

namespace GuIltyAccountManager.Views
{
    public class AccountViewModel
    {
        public RobloxAccount Account { get; }
        public string DisplayName    => string.IsNullOrEmpty(Account.Alias) ? Account.Username : Account.Alias;
        public string Group          => Account.Group;
        public string AvatarUrl      => Account.AvatarUrl;
        public string GroupAndRobux  => Account.Robux >= 0
            ? $"{Account.Group}  •  R$ {Account.Robux:N0}"
            : Account.Group;

        // ── Presence dot ─────────────────────────────────────────────────────
        public SolidColorBrush PresenceBrush
        {
            get
            {
                var c = Account.PresenceType switch
                {
                    2 => Color.FromRgb(0x22, 0xc5, 0x5e), // green — in game
                    1 => Color.FromRgb(0xea, 0xb3, 0x08), // yellow — online
                    _ => Color.FromRgb(0x6b, 0x72, 0x80)  // gray — offline
                };
                return new SolidColorBrush(c);
            }
        }

        public string ListSubtitle
        {
            get
            {
                if (Account.PresenceType == 2) return "In Game";
                if (Account.PresenceType == 1) return "Online";
                if (!string.IsNullOrEmpty(Account.Group) && Account.Group != "Default")
                    return Account.Group;
                return Account.Robux >= 0 ? $"R$ {Account.Robux:N0}" : "Offline";
            }
        }

        public AccountViewModel(RobloxAccount a) => Account = a;
    }

    /// <summary>Lightweight outfit entry for the avatar-tools combo.</summary>
    public record OutfitInfo(long Id, string Name);

    public class ServerViewModel
    {
        public string Id        { get; set; } = "";
        public int    Playing   { get; set; }
        public int    MaxPlayers{ get; set; }
        public int    Ping      { get; set; }
    }

    public class InstanceViewModel
    {
        public int    Pid       { get; set; }
        public string Name      { get; set; } = "";
        public string StartTime { get; set; } = "";
        public string Memory    { get; set; } = "";
    }

    public class PresenceViewModel
    {
        public RobloxAccount Account    { get; set; } = null!;
        public string DisplayName       { get; set; } = "";
        public string AvatarUrl         { get; set; } = "";
        public string StatusText        { get; set; } = "Offline";
        public long   PlaceId           { get; set; }
        public string? JobId            { get; set; }
        public string JoinVisible       { get; set; } = "Collapsed";
    }

    public partial class MainWindow : Window
    {
        private List<RobloxAccount>              _accounts         = new();
        private List<Models.SavedServer>         _savedServers     = new();
        private AppSettings                      _settings         = new();
        private readonly RobloxApiService        _api              = new();
        private readonly LocalServerService      _server           = new();
        private readonly WatchdogService         _watchdog;
        private ObservableCollection<AccountViewModel> _filtered   = new();
        private AccountViewModel?                _selected;
        private bool                             _suppress         = false;
        private CancellationTokenSource?         _multiLaunchCts;
        private Models.MacroLibrary              _macroLibrary     = new();
        private CancellationTokenSource?         _automationCts;
        private GlobalHotkeyService?             _hotkeys;
        private DispatcherTimer?                 _announcementTimer;
        private bool                             _closingAnimated;

        public MainWindow()
        {
            _watchdog = new WatchdogService(_api);
            _watchdog.OnStatusUpdate  += msg => SetStatus(msg);
            _watchdog.OnCrashDetected += _ => Dispatcher.InvokeAsync(RefreshInstanceList);

            InitializeComponent();

            _settings = StorageService.LoadSettings();

            if (_settings.PasswordEnabled)
            {
                Visibility = Visibility.Hidden;
                var dlg = new PasswordDialog(_settings);
                if (dlg.ShowDialog() != true) { Application.Current.Shutdown(); return; }
                Visibility = Visibility.Visible;
            }

            _accounts     = StorageService.LoadAccounts();
            _savedServers = StorageService.LoadSavedServers();
            DiscordRpcService.Initialize();
            _ = LicenseService.InitAsync(_settings.LicenseKey);
            SetupServer();
            AccountListBox.ItemsSource   = _filtered;
            AccountSelectorCombo.ItemsSource = _filtered;
            RefreshList();
            RefreshSavedServerList();
            ApplySettingsToUI();
            UpdatePasswordButtons();
            LoadMacroLibrary();
            Loaded += MainWindow_Loaded;
            Closed += (_, _) =>
            {
                _hotkeys?.Dispose();
                // We use OnExplicitShutdown so WPF won't auto-quit — do it here.
                System.Windows.Application.Current.Shutdown();
            };
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var helper = new WindowInteropHelper(this);
            _hotkeys = new GlobalHotkeyService(
                helper.Handle, _settings.HotkeyRecord, _settings.HotkeyPlay, _settings.HotkeyStop);
            _hotkeys.OnRecord += () => Dispatcher.InvokeAsync(() => RecordSession_Click(this, new RoutedEventArgs()));
            _hotkeys.OnPlay   += () => Dispatcher.InvokeAsync(() => PlaySession_Click(this, new RoutedEventArgs()));
            _hotkeys.OnStop   += () => Dispatcher.InvokeAsync(() => StopSession_Click(this, new RoutedEventArgs()));

            UpdateAccountUI();

            _announcementTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(5)
            };
            _announcementTimer.Tick += async (_, _) => await PollAnnouncementAsync();
            _announcementTimer.Start();
            _ = PollAnnouncementAsync();
        }

        private async Task PollAnnouncementAsync()
        {
            var info = await AnnouncementService.GetActiveAsync();
            if (info == null || string.IsNullOrEmpty(info.Message))
            {
                AnnouncementBar.Visibility = Visibility.Collapsed;
                return;
            }

            Color rgb = info.Type switch
            {
                "warning" => Color.FromRgb(251, 191, 36),
                "danger"  => Color.FromRgb(248, 113, 113),
                "success" => Color.FromRgb(52,  211, 153),
                _         => Color.FromRgb(96,  165, 250),
            };

            PackIconKind iconKind = info.Type switch
            {
                "warning" => PackIconKind.AlertOutline,
                "danger"  => PackIconKind.AlertCircleOutline,
                "success" => PackIconKind.CheckCircleOutline,
                _         => PackIconKind.InformationOutline,
            };

            AnnounceText.Text       = info.Message;
            AnnounceIcon.Kind       = iconKind;
            AnnounceIcon.Foreground = new SolidColorBrush(rgb);
            AnnouncementBar.Background  = new SolidColorBrush(Color.FromArgb(22, rgb.R, rgb.G, rgb.B));
            AnnouncementBar.BorderBrush = new SolidColorBrush(Color.FromArgb(55, rgb.R, rgb.G, rgb.B));
            AnnouncementBar.Visibility  = Visibility.Visible;
        }

        private void DismissAnnouncement_Click(object sender, RoutedEventArgs e) =>
            AnnouncementBar.Visibility = Visibility.Collapsed;

        private void LoadMacroLibrary()
        {
            _macroLibrary = MacroStorageService.Load();
            RefreshMacroCombos();
            RefreshWindowLayoutText();
        }

        private void RefreshMacroCombos()
        {
            var sessions = _macroLibrary.Macros.OrderBy(m => m.Name).ToList();
            SessionCombo.ItemsSource = sessions;
            if (SessionCombo.SelectedIndex < 0 && sessions.Count > 0)
                SessionCombo.SelectedIndex = 0;

            var gems = _macroLibrary.Macros
                .Where(m => m.Category == "GemTier")
                .OrderBy(m => m.Name)
                .ToList();
            GemTierCombo.ItemsSource = gems;
            if (gems.Count > 0 && GemTierCombo.SelectedIndex < 0)
                GemTierCombo.SelectedIndex = 0;

            UpdateSessionStepsLabel(GetCurrentSession());
        }

        private GameMacro? GetCurrentSession()
        {
            if (SessionCombo.SelectedItem is GameMacro m) return m;
            string name = SessionCombo.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(name)) return null;
            return MacroStorageService.GetOrCreateSession(_macroLibrary, name);
        }

        private void UpdateSessionStepsLabel(GameMacro? macro)
        {
            SessionStepsText.Text = macro == null
                ? "0 steps recorded"
                : $"{macro.Steps.Count} step(s) in \"{macro.Name}\"";
        }

        private void RefreshWindowLayoutText()
        {
            var layouts = WindowLayoutService.ScanLayouts();
            if (layouts.Count == 0)
            {
                WindowLayoutText.Text = "0 windows tracked";
                return;
            }
            var first = layouts[0];
            WindowLayoutText.Text =
                $"{layouts.Count} window(s) — client {first.ClientWidth}×{first.ClientHeight}px (relative clicks work on all)";
        }

        // ── Data ──────────────────────────────────────────────────────────────

        private void RefreshList(string filter = "")
        {
            _filtered.Clear();
            foreach (var a in _accounts)
            {
                string name = string.IsNullOrEmpty(a.Alias) ? a.Username : a.Alias;
                if (string.IsNullOrEmpty(filter) ||
                    name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    a.Group.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    _filtered.Add(new AccountViewModel(a));
            }
            DiscordRpcService.Update(_accounts.Count, MultiInstanceService.GetRunningInstances().Length);
        }

        private void ApplySettingsToUI()
        {
            _suppress = true;
            for (int i = 0; i < ThemeCombo.Items.Count; i++)
                if (((ComboBoxItem)ThemeCombo.Items[i]).Content.ToString() == _settings.Theme)
                { ThemeCombo.SelectedIndex = i; break; }
            App.ApplyTheme(_settings.Theme);
            ServerEnabledCheck.IsChecked    = _settings.ServerEnabled;
            PortBox.Text                    = _settings.ServerPort.ToString();
            TokenBox.Text                   = _settings.ServerToken;
            GetCookieCheck.IsChecked        = _settings.GetCookieEnabled;
            GetAccountsCheck.IsChecked      = _settings.GetAccountsEnabled;
            LaunchDelayBox.Text             = _settings.LaunchDelay.ToString();
            MultiInstanceCheck.IsChecked    = _settings.MultiInstanceEnabled;
            CheckActiveCheck.IsChecked      = _settings.CheckActiveBeforeLaunch;
            CaptchaApiKeyBox.Text           = _settings.CaptchaApiKey;
            if (FindName("CaptchaProviderCombo") is System.Windows.Controls.ComboBox providerCombo)
            {
                for (int i = 0; i < providerCombo.Items.Count; i++)
                {
                    if (providerCombo.Items[i] is System.Windows.Controls.ComboBoxItem ci &&
                        ci.Content?.ToString() == _settings.CaptchaProvider)
                    { providerCombo.SelectedIndex = i; break; }
                }
                if (providerCombo.SelectedIndex < 0) providerCombo.SelectedIndex = 0;
            }
            if (string.IsNullOrEmpty(_settings.ServerToken))
            {
                _settings.ServerToken = EncryptionService.GenerateToken();
                TokenBox.Text = _settings.ServerToken;
                StorageService.SaveSettings(_settings);
            }
            _suppress = false;
        }

        private void SetupServer()
        {
            _server.Settings    = _settings;
            _server.GetAccounts = () => _accounts;
            _server.FindAccount = name => _accounts.FirstOrDefault(a =>
                a.Username.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                a.Alias.Equals(name, StringComparison.OrdinalIgnoreCase));
            _server.LaunchAccount = async (cookie, placeId, serverId) =>
                await _api.LaunchGameAsync(cookie, placeId, serverId);
            if (_settings.ServerEnabled)
                _server.Start(_settings.ServerPort, _settings.ServerToken);
        }

        // ── Window chrome ─────────────────────────────────────────────────────

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal : WindowState.Maximized;
            else DragMove();
        }
        private void Minimize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState.Minimized;
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (_closingAnimated) return;
            _closingAnimated = true;
            _server.Stop();
            DiscordRpcService.Shutdown();

            var sb = new System.Windows.Media.Animation.Storyboard();

            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 1, To = 0, Duration = TimeSpan.FromSeconds(0.18),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            System.Windows.Media.Animation.Storyboard.SetTarget(fadeOut, this);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(fadeOut, new PropertyPath(UIElement.OpacityProperty));
            sb.Children.Add(fadeOut);

            var scaleX = new System.Windows.Media.Animation.DoubleAnimation
            {
                To = 0.95, Duration = TimeSpan.FromSeconds(0.18),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            System.Windows.Media.Animation.Storyboard.SetTarget(scaleX, WindowScale);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(scaleX, new PropertyPath(ScaleTransform.ScaleXProperty));
            sb.Children.Add(scaleX);

            var scaleY = new System.Windows.Media.Animation.DoubleAnimation
            {
                To = 0.95, Duration = TimeSpan.FromSeconds(0.18),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            System.Windows.Media.Animation.Storyboard.SetTarget(scaleY, WindowScale);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(scaleY, new PropertyPath(ScaleTransform.ScaleYProperty));
            sb.Children.Add(scaleY);

            sb.Completed += (_, _) => Close();
            sb.Begin();
        }

        // ── Navigation ────────────────────────────────────────────────────────

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            string tag = ((Button)sender).Tag.ToString()!;
            PageAccounts.Visibility  = tag == "Accounts"  ? Visibility.Visible : Visibility.Collapsed;
            PageServers.Visibility   = tag == "Servers"   ? Visibility.Visible : Visibility.Collapsed;
            PageInstances.Visibility = tag == "Instances" ? Visibility.Visible : Visibility.Collapsed;
            PageMacros.Visibility    = tag == "Macros"    ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility  = tag == "Settings"  ? Visibility.Visible : Visibility.Collapsed;
            UpdateNavState(tag);
            if (tag == "Instances")
            {
                RefreshInstanceList();
                RefreshWindowLayoutText();
            }
            UIElement? page = tag switch
            {
                "Accounts"  => PageAccounts,
                "Servers"   => PageServers,
                "Instances" => PageInstances,
                "Macros"    => PageMacros,
                "Settings"  => PageSettings,
                _           => null
            };
            if (page != null) AnimatePageIn(page);
        }

        private static void AnimatePageIn(UIElement page)
        {
            var anim = new System.Windows.Media.Animation.DoubleAnimation(0, 1,
                new System.Windows.Duration(TimeSpan.FromMilliseconds(170)))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase
                    { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };
            page.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private void UpdateNavState(string tag)
        {
            var active   = new SolidColorBrush(Color.FromRgb(196, 181, 253)); // #c4b5fd
            var inactive = new SolidColorBrush(Color.FromRgb(104, 104, 128)); // #686880

            NavAccounts.Foreground  = tag == "Accounts"  ? active : inactive;
            NavServers.Foreground   = tag == "Servers"   ? active : inactive;
            NavInstances.Foreground = tag == "Instances" ? active : inactive;
            NavMacros.Foreground    = tag == "Macros"    ? active : inactive;
            NavSettings.Foreground  = tag == "Settings"  ? active : inactive;

            NavIndAccounts.Visibility  = tag == "Accounts"  ? Visibility.Visible : Visibility.Collapsed;
            NavIndServers.Visibility   = tag == "Servers"   ? Visibility.Visible : Visibility.Collapsed;
            NavIndInstances.Visibility = tag == "Instances" ? Visibility.Visible : Visibility.Collapsed;
            NavIndMacros.Visibility    = tag == "Macros"    ? Visibility.Visible : Visibility.Collapsed;
            NavIndSettings.Visibility  = tag == "Settings"  ? Visibility.Visible : Visibility.Collapsed;
        }

        // ── Account list ──────────────────────────────────────────────────────

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            RefreshList(SearchBox.Text);

        private void AccountListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _selected = AccountListBox.SelectedItem as AccountViewModel;
            if (_selected == null)
            {
                EmptyState.Visibility   = Visibility.Visible;
                AccountDetail.Visibility = Visibility.Collapsed;
                return;
            }
            EmptyState.Visibility   = Visibility.Collapsed;
            AccountDetail.Visibility = Visibility.Visible;
            PopulateDetail(_selected.Account);
        }

        private void PopulateDetail(RobloxAccount a)
        {
            _suppress = true;
            DetailUsername.Text = a.Username;
            DetailAlias.Text    = string.IsNullOrEmpty(a.Alias) ? "" : $"aka {a.Alias}";
            DetailRobux.Text    = a.Robux >= 0 ? $"R$ {a.Robux:N0}" : "";
            if (!string.IsNullOrEmpty(a.AvatarUrl))
                DetailAvatarImg.Source =
                    new System.Windows.Media.Imaging.BitmapImage(new Uri(a.AvatarUrl));
            AliasBox.Text       = a.Alias;
            DescriptionBox.Text = a.Description;
            GroupBox.Text       = a.Group;
            PlaceIdBox.Text     = a.PreferredPlaceId ?? "";
            ServerIdBox.Text    = a.PreferredServerId ?? "";
            VipCodeBox.Text     = a.VipCode ?? "";
            SaveButton.IsEnabled = false;
            _suppress = false;
        }

        private void FieldChanged(object sender, TextChangedEventArgs e)
        { if (!_suppress) SaveButton.IsEnabled = true; }

        private void SaveAccount_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            var a          = _selected.Account;
            a.Alias        = AliasBox.Text.Trim();
            a.Description  = DescriptionBox.Text.Trim();
            a.Group        = GroupBox.Text.Trim();
            a.PreferredPlaceId  = PlaceIdBox.Text.Trim();
            a.PreferredServerId = ServerIdBox.Text.Trim();
            a.VipCode      = VipCodeBox.Text.Trim();
            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
            SaveButton.IsEnabled = false;
            SetStatus("Account saved.");
        }

        // ── Add account ───────────────────────────────────────────────────────

        private async void AddAccount_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AddAccountDialog { Owner = this };
            if (dlg.ShowDialog() != true) return;
            SetStatus("Verifying cookie…");
            try
            {
                var (userId, username, displayName, avatarUrl) =
                    await _api.GetAccountInfoAsync(dlg.Cookie);
                var acct = new RobloxAccount
                {
                    Username        = username,
                    DisplayName     = displayName,
                    UserId          = userId,
                    AvatarUrl       = avatarUrl,
                    EncryptedCookie = EncryptionService.Encrypt(dlg.Cookie)
                };
                // Fetch Robux in background
                _ = Task.Run(async () =>
                {
                    long robux = await _api.GetRobuxAsync(dlg.Cookie);
                    acct.Robux = robux;
                    Dispatcher.Invoke(() =>
                    {
                        StorageService.SaveAccounts(_accounts);
                        RefreshList(SearchBox.Text);
                    });
                });
                _accounts.Add(acct);
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                SetStatus($"Added {username}.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to verify cookie:\n{ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Failed to add account.");
            }
        }

        // ── Login with credentials ────────────────────────────────────────────

        private async void LoginAccount_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new LoginDialog { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Cookie)) return;

            string cookie = dlg.Cookie!;
            SetStatus($"Adding {dlg.Username}…");
            try
            {
                var (userId, username, displayName, avatarUrl) =
                    await _api.GetAccountInfoAsync(cookie);

                bool exists = _accounts.Any(a =>
                    a.UserId == userId ||
                    a.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
                if (exists)
                {
                    SetStatus($"{username} is already in the list.");
                    return;
                }

                var acct = new RobloxAccount
                {
                    Username        = username,
                    DisplayName     = displayName,
                    UserId          = userId,
                    AvatarUrl       = avatarUrl,
                    EncryptedCookie = EncryptionService.Encrypt(cookie)
                };

                _ = Task.Run(async () =>
                {
                    long robux = await _api.GetRobuxAsync(cookie);
                    acct.Robux = robux;
                    Dispatcher.Invoke(() =>
                    {
                        StorageService.SaveAccounts(_accounts);
                        RefreshList(SearchBox.Text);
                    });
                });

                _accounts.Add(acct);
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                SetStatus($"Added {username}.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to verify account after login:\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Failed to add account.");
            }
        }

        // ── Import from Chrome ────────────────────────────────────────────────

        private async void ImportFromChrome_Click(object sender, RoutedEventArgs e)
        {
            SetStatus("Reading .ROBLOSECURITY from Chrome…");

            if (!CookieImportService.TryImportFromChrome(out string cookie, out string importError))
            {
                SetStatus("Chrome import failed.");
                MessageBox.Show(importError, "Chrome Import Failed",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetStatus("Verifying Chrome cookie…");
            try
            {
                var (userId, username, displayName, avatarUrl) =
                    await _api.GetAccountInfoAsync(cookie);

                bool exists = _accounts.Any(a =>
                    a.UserId == userId ||
                    a.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
                if (exists)
                {
                    SetStatus($"{username} is already in the list.");
                    return;
                }

                var acct = new RobloxAccount
                {
                    Username        = username,
                    DisplayName     = displayName,
                    UserId          = userId,
                    AvatarUrl       = avatarUrl,
                    EncryptedCookie = EncryptionService.Encrypt(cookie)
                };

                _ = Task.Run(async () =>
                {
                    long robux = await _api.GetRobuxAsync(cookie);
                    acct.Robux = robux;
                    Dispatcher.Invoke(() =>
                    {
                        StorageService.SaveAccounts(_accounts);
                        RefreshList(SearchBox.Text);
                    });
                });

                _accounts.Add(acct);
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                SetStatus($"Added {username} from Chrome.");
            }
            catch (Exception ex)
            {
                SetStatus("Failed to verify Chrome cookie.");
                MessageBox.Show($"Cookie was read but failed verification:\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ── Bulk login ────────────────────────────────────────────────────────

        // Returns true if the user has Pro, otherwise shows the upgrade prompt.
        private bool RequirePro(string featureName)
        {
            if (LicenseService.IsPro) return true;
            var result = MessageBox.Show(
                $"{featureName} is a Pro feature.\n\n" +
                "Get a license key at guiltyhub.lol to unlock bulk login, " +
                "browser password import, and captcha solving.\n\n" +
                "Open license activation now?",
                "GuIlty Account Manager Pro",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (result == MessageBoxResult.Yes)
                ManageLicense_Click(this, new RoutedEventArgs());
            return false;
        }

        private void ManageLicense_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new LicenseKeyDialog
            {
                Owner      = this,
                InitialKey = _settings.LicenseKey
            };
            if (dlg.ShowDialog() != true) return;

            _settings.LicenseKey = dlg.ResultKey;
            StorageService.SaveSettings(_settings);
            SetStatus(string.IsNullOrEmpty(dlg.ResultKey)
                ? "License deactivated."
                : $"License activated — plan: {LicenseService.Plan}");
        }

        private void AccountLogin_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AppLoginDialog { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _ = SupabaseAuthService.LoadProfileAsync();
                UpdateAccountUI();
            }
        }

        private async void AccountLogout_Click(object sender, RoutedEventArgs e)
        {
            await SupabaseAuthService.SignOutAsync();
            UpdateAccountUI();
            SetStatus("Signed out of GuIltyHub account.");
        }

        private void ChatBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!SupabaseAuthService.IsLoggedIn)
            {
                var login = new AppLoginDialog { Owner = this };
                login.ShowDialog();
                UpdateAccountUI();
                if (!SupabaseAuthService.IsLoggedIn) return;
            }

            var chat = new ChatWindow { Owner = this };
            chat.Show();
        }

        internal void UpdateAccountUI()
        {
            bool loggedIn = SupabaseAuthService.IsLoggedIn;
            bool isVip    = SupabaseAuthService.Plan == "vip";

            AccountDisplayName.Text = loggedIn
                ? SupabaseAuthService.DisplayName
                : "Guest";

            AccountEmail.Text = loggedIn
                ? SupabaseAuthService.Email
                : "Not signed in";

            LoginBtn.Visibility   = loggedIn ? Visibility.Collapsed : Visibility.Visible;
            LogoutBtn.Visibility  = loggedIn ? Visibility.Visible   : Visibility.Collapsed;
            GetVipBtn.Visibility  = (loggedIn && !isVip) ? Visibility.Visible : Visibility.Collapsed;

            string userLabel = loggedIn
                ? (isVip ? $"· {SupabaseAuthService.Email}  ⭐ VIP"
                         : $"· {SupabaseAuthService.Email}")
                : "· Guest mode";
            UserStatusText.Text = userLabel;
        }

        private void GetVip_Click(object sender, RoutedEventArgs e)
        {
            var store = new StoreDialog { Owner = this };
            store.Show();
        }

        private async void BulkLogin_Click(object sender, RoutedEventArgs e)
        {
            if (!RequirePro("Bulk Login via Credentials")) return;

            string? captchaKey = string.IsNullOrWhiteSpace(_settings.CaptchaApiKey)
                ? null : _settings.CaptchaApiKey;
            string? captchaUrl = captchaKey != null
                ? (CaptchaSolverService.ProviderUrls.TryGetValue(
                       _settings.CaptchaProvider, out var u) ? u : _settings.CaptchaProvider)
                : null;

            var dlg = new BulkLoginDialog(captchaKey, captchaUrl) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.AddedAccounts.Count == 0) return;

            int dupes = 0;
            foreach (var acct in dlg.AddedAccounts)
            {
                bool exists = _accounts.Any(a =>
                    a.UserId == acct.UserId ||
                    a.Username.Equals(acct.Username, StringComparison.OrdinalIgnoreCase));
                if (exists) { dupes++; continue; }
                _accounts.Add(acct);
            }

            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);

            int added = dlg.AddedAccounts.Count - dupes;
            string msg = dupes > 0
                ? $"Logged in {added} new account(s). {dupes} skipped (already in list)."
                : $"Logged in {added} account(s).";
            SetStatus(msg);

            await Task.Delay(3000);
            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
        }

        // ── Verify & clean ────────────────────────────────────────────────────

        private void VerifyAccounts_Click(object sender, RoutedEventArgs e)
        {
            if (_accounts.Count == 0)
            {
                MessageBox.Show("No accounts to verify.", "Empty",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new VerifyAccountsDialog(_accounts) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.InvalidAccounts.Count == 0) return;

            int count = dlg.InvalidAccounts.Count;
            foreach (var acct in dlg.InvalidAccounts)
                _accounts.Remove(acct);

            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
            EmptyState.Visibility    = Visibility.Visible;
            AccountDetail.Visibility = Visibility.Collapsed;
            SetStatus($"Removed {count} invalid account(s).");
        }

        // ── Bulk add ──────────────────────────────────────────────────────────

        private async void BulkAdd_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new BulkAddDialog { Owner = this };
            if (dlg.ShowDialog() != true || dlg.AddedAccounts.Count == 0) return;

            int dupes = 0;
            foreach (var acct in dlg.AddedAccounts)
            {
                bool exists = _accounts.Any(a =>
                    a.UserId == acct.UserId ||
                    a.Username.Equals(acct.Username, StringComparison.OrdinalIgnoreCase));
                if (exists) { dupes++; continue; }
                _accounts.Add(acct);
            }

            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);

            int added = dlg.AddedAccounts.Count - dupes;
            string msg = dupes > 0
                ? $"Imported {added} new account(s). {dupes} skipped (already in list)."
                : $"Imported {added} account(s).";
            SetStatus(msg);

            // Back-fill Robux for newly added accounts (already fetching in BulkAddDialog background tasks)
            await Task.Delay(3000);
            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
        }

        // ── Bulk remove ───────────────────────────────────────────────────────

        private void BulkRemove_Click(object sender, RoutedEventArgs e)
        {
            if (_accounts.Count == 0)
            {
                MessageBox.Show("No accounts to remove.", "Empty",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new BulkRemoveDialog(_accounts) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.AccountsToRemove.Count == 0) return;

            foreach (var acct in dlg.AccountsToRemove)
                _accounts.Remove(acct);

            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
            EmptyState.Visibility    = Visibility.Visible;
            AccountDetail.Visibility = Visibility.Collapsed;
            SetStatus($"Removed {dlg.AccountsToRemove.Count} account(s).");
        }

        // ── Follow all accounts to a user ─────────────────────────────────────

        private async void FollowAll_Click(object sender, RoutedEventArgs e)
        {
            if (_accounts.Count == 0)
            {
                MessageBox.Show("No accounts to launch.", "Empty",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new InputDialog("Follow All to User",
                "Enter the Roblox username to follow.\n\n" +
                "All accounts will join their active server. " +
                "If the server is full, they will join a random server instead.")
            { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value)) return;

            string targetUsername = dlg.Value.Trim();
            SetStatus($"Looking up {targetUsername}…");

            var presence = await _api.GetUserPresenceAsync(targetUsername);
            if (presence == null)
            {
                MessageBox.Show(
                    $"{targetUsername} is not currently in a game, or their profile is private.",
                    "Not In Game", MessageBoxButton.OK, MessageBoxImage.Warning);
                SetStatus("Follow all cancelled — user not in game.");
                return;
            }

            long    placeId = presence.Value.placeId;
            string? jobId   = presence.Value.jobId;

            // Check if the server is full; fall back to random server if so
            if (!string.IsNullOrEmpty(jobId))
            {
                SetStatus($"Checking server capacity…");
                bool isFull = await _api.IsServerFullAsync(placeId, jobId);
                if (isFull)
                {
                    SetStatus($"{targetUsername}'s server is full — will join a random server instead.");
                    await Task.Delay(1500);
                    jobId = null; // random server
                }
                else
                {
                    SetStatus($"Server has space — all accounts will join {targetUsername}'s server.");
                    await Task.Delay(800);
                }
            }

            if (!int.TryParse(MultiDelayBox.Text, out int delay)) delay = 8;
            await RunMultiLaunch(_filtered.ToList(), placeId, jobId, null, delay);
        }

        // ── Scan PC for Accounts ──────────────────────────────────────────────

        private async void ScanCookies_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new ScanCookiesDialog(_accounts) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.NewAccounts.Count == 0) return;

            int added = 0;
            foreach (var acct in dlg.NewAccounts)
            {
                bool exists = _accounts.Any(a => a.UserId == acct.UserId);
                if (exists) continue;
                _accounts.Add(acct);
                added++;
            }

            if (added > 0)
            {
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                SetStatus($"Imported {added} account(s) from PC scan.");

                // Fetch Robux for all new accounts in the background
                foreach (var acct in dlg.NewAccounts)
                {
                    var a = acct;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            string cookie = EncryptionService.Decrypt(a.EncryptedCookie);
                            long robux = await _api.GetRobuxAsync(cookie);
                            a.Robux = robux;
                            Dispatcher.Invoke(() =>
                            {
                                StorageService.SaveAccounts(_accounts);
                                RefreshList(SearchBox.Text);
                            });
                        }
                        catch { }
                    });
                }
            }
        }

        // ── Remove account ────────────────────────────────────────────────────

        private void RemoveAccount_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string name = _selected.DisplayName;
            if (MessageBox.Show($"Remove {name}?", "Confirm",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _accounts.Remove(_selected.Account);
            StorageService.SaveAccounts(_accounts);
            RefreshList(SearchBox.Text);
            EmptyState.Visibility    = Visibility.Visible;
            AccountDetail.Visibility = Visibility.Collapsed;
            SetStatus($"Removed {name}.");
        }

        // ── Cookie refresh ────────────────────────────────────────────────────

        private async void RefreshCookie_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            await PromptCookieRefreshAsync(_selected);
        }

        private async Task<bool> PromptCookieRefreshAsync(AccountViewModel vm)
        {
            var dlg = new RefreshCookieDialog(vm.DisplayName) { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.NewCookie)) return false;

            string newCookie = dlg.NewCookie!;
            SetStatus($"Verifying new cookie for {vm.DisplayName}…");
            try
            {
                var (userId, username, displayName, avatarUrl) =
                    await _api.GetAccountInfoAsync(newCookie);

                vm.Account.EncryptedCookie = EncryptionService.Encrypt(newCookie);
                vm.Account.UserId          = userId;
                vm.Account.Username        = username;
                vm.Account.DisplayName     = displayName;
                vm.Account.AvatarUrl       = avatarUrl;
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                SetStatus($"Cookie updated for {username}.");
                return true;
            }
            catch
            {
                MessageBox.Show(
                    "The cookie you provided is invalid or already expired.\nPlease log in again and try a fresh cookie.",
                    "Invalid Cookie", MessageBoxButton.OK, MessageBoxImage.Warning);
                SetStatus("Cookie update failed — invalid cookie.");
                return false;
            }
        }

        // ── Launch ────────────────────────────────────────────────────────────

        private async void LaunchAccount_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            if (!long.TryParse(PlaceIdBox.Text.Trim(), out long placeId))
            {
                MessageBox.Show("Set a Place ID in Launch Settings first.",
                    "Missing Place ID", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string cookie   = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            string? jobId   = string.IsNullOrWhiteSpace(ServerIdBox.Text) ? null : ServerIdBox.Text.Trim();
            string? vipCode = string.IsNullOrWhiteSpace(VipCodeBox.Text)  ? null : VipCodeBox.Text.Trim();

            // Check if already in-game
            var singleTarget = new List<AccountViewModel> { _selected };
            if (!await CheckActiveSessionsAsync(singleTarget, multiLaunch: false)) return;

            // Check cookie before trying to launch
            SetStatus($"Checking cookie for {_selected.DisplayName}…");
            if (!await _api.IsCookieValidAsync(cookie))
            {
                SetStatus($"Cookie expired for {_selected.DisplayName} — prompting refresh.");
                bool refreshed = await PromptCookieRefreshAsync(_selected);
                if (!refreshed) return;
                cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            }

            SetStatus($"Launching {_selected.DisplayName}…");
            try
            {
                if (_settings.MultiInstanceEnabled) MultiInstanceService.StartMutexWatcher();
                await _api.LaunchGameAsync(cookie, placeId, jobId, vipCode);
                SetStatus($"Launched {_selected.DisplayName}.");
            }
            catch (Exception ex)
            {
                SetStatus("Launch failed.");
                MessageBox.Show(ex.Message, "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ── Active session check ──────────────────────────────────────────────

        // Returns false if the user cancelled (should abort launch).
        // For multi-launch, also filters out active accounts when user picks SkipActive.
        private async Task<bool> CheckActiveSessionsAsync(
            List<AccountViewModel> targets, bool multiLaunch,
            Action<List<AccountViewModel>>? updateTargets = null)
        {
            if (!_settings.CheckActiveBeforeLaunch) return true;

            var userIds = targets.Select(t => t.Account.UserId).Where(id => id > 0).ToList();
            if (userIds.Count == 0) return true;

            SetStatus("Checking if accounts are already in-game…");
            var presenceData = await _api.GetPresencesAsync(userIds);
            var presences    = presenceData["userPresences"] as Newtonsoft.Json.Linq.JArray;
            if (presences == null) return true;

            var activeSessions = new List<(RobloxAccount account, string location)>();
            var activeIds      = new HashSet<long>();

            foreach (var p in presences)
            {
                if ((p["userPresenceType"]?.Value<int>() ?? 0) != 2) continue;
                long uid     = p["userId"]?.Value<long>() ?? 0;
                string loc   = p["lastLocation"]?.Value<string>() ?? "an active game";
                var vm       = targets.FirstOrDefault(t => t.Account.UserId == uid);
                if (vm == null) continue;
                activeSessions.Add((vm.Account, loc));
                activeIds.Add(uid);
            }

            if (activeSessions.Count == 0) return true;

            var dlg = new ActiveSessionsDialog(activeSessions, showSkipButton: multiLaunch)
                { Owner = this };
            dlg.ShowDialog();

            if (dlg.Action == ActiveSessionAction.Cancel)
            {
                SetStatus("Launch cancelled.");
                return false;
            }

            if (dlg.Action == ActiveSessionAction.SkipActive && updateTargets != null)
            {
                var filtered = targets.Where(t => !activeIds.Contains(t.Account.UserId)).ToList();
                updateTargets(filtered);
            }

            return true;
        }

        // ── Follow user ───────────────────────────────────────────────────────

        private async void FollowUser_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) { MessageBox.Show("Select an account first."); return; }
            string target = FollowUsernameBox.Text.Trim();
            if (string.IsNullOrEmpty(target)) return;
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Finding {target}…");
            try
            {
                await _api.FollowUserAsync(cookie, target);
                SetStatus($"Joined {target}'s server.");
            }
            catch (Exception ex)
            {
                SetStatus("Follow failed.");
                MessageBox.Show(ex.Message, "Follow Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void ContextFollowUser_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            var dlg = new InputDialog("Follow User", "Enter the Roblox username to follow:") { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Value)) return;
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Finding {dlg.Value}…");
            try
            {
                await _api.FollowUserAsync(cookie, dlg.Value);
                SetStatus($"Joined {dlg.Value}'s server.");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error"); }
        }

        // ── Multi launch ──────────────────────────────────────────────────────

        private async void LaunchAll_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(MultiPlaceIdBox.Text.Trim(), out long placeId))
            {
                MessageBox.Show("Enter a valid Place ID.", "Required",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(MultiDelayBox.Text, out int delay)) delay = 8;

            // Resolve server ID based on join mode
            int    mode  = JoinModeCombo.SelectedIndex; // 0=Any 1=Lowest 2=RandomLow 3=Specific
            string? jobId = null;

            if (mode == 1)
            {
                SetStatus("Finding lowest pop server…");
                jobId = await _api.GetLowestPopServerIdAsync(placeId);
                if (jobId == null) { SetStatus("Could not find a server."); return; }
            }
            else if (mode == 2)
            {
                SetStatus("Finding random low pop server…");
                jobId = await _api.GetRandomLowPopServerIdAsync(placeId);
                if (jobId == null) { SetStatus("No low pop servers found, using any."); }
            }
            else if (mode == 3)
            {
                jobId = string.IsNullOrWhiteSpace(MultiServerIdBox.Text)
                    ? null : MultiServerIdBox.Text.Trim();
            }

            await RunMultiLaunch(_filtered.ToList(), placeId, jobId, null, delay);
        }

        private async Task RunMultiLaunch(List<AccountViewModel> targets, long placeId,
            string? jobId, string? vipCode, int delay)
        {
            // Check which accounts are already in-game before starting
            if (!await CheckActiveSessionsAsync(targets, multiLaunch: true,
                updateTargets: filtered => targets = filtered)) return;

            _multiLaunchCts = new CancellationTokenSource();
            var token = _multiLaunchCts.Token;
            int count = 0;

            foreach (var vm in targets)
            {
                if (token.IsCancellationRequested) break;
                string cookie     = EncryptionService.Decrypt(vm.Account.EncryptedCookie);
                var    preLaunch  = _watchdog.SnapshotPids();
                SetStatus($"Launching {vm.DisplayName} ({++count}/{targets.Count})…");
                try
                {
                    if (_settings.MultiInstanceEnabled) MultiInstanceService.StartMutexWatcher();
                    await _api.LaunchGameAsync(cookie, placeId, jobId, vipCode);
                }
                catch { SetStatus($"Failed to launch {vm.DisplayName}, skipping."); continue; }

                // Wait then map the new PID to this account
                int waitMs = Math.Max(delay * 1000, 10_000);
                if (count < targets.Count && !token.IsCancellationRequested)
                    await Task.Delay(waitMs, token).ContinueWith(_ => { });

                _watchdog.TrackAfterLaunch(
                    vm.Account, cookie, placeId, jobId, vipCode, preLaunch);
            }
            SetStatus($"Done — launched {count} account(s).");
            _multiLaunchCts = null;
        }

        private void StopLaunch_Click(object sender, RoutedEventArgs e)
        {
            _multiLaunchCts?.Cancel();
            SetStatus("Multi-launch stopped.");
        }

        // ── Quick actions ─────────────────────────────────────────────────────

        private void CopyCookie_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            Clipboard.SetText(cookie);
            SetStatus("Cookie copied to clipboard.");
        }

        private async void CopyAuthTicket_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            SetStatus("Getting auth ticket…");
            try
            {
                string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
                string ticket = await _api.GetAuthTicketAsync(cookie);
                Clipboard.SetText(ticket);
                SetStatus("Auth ticket copied to clipboard.");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error"); SetStatus("Failed."); }
        }

        private async void ViewDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            SetStatus("Fetching details…");
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            var info = await _api.GetDetailedInfoAsync(cookie, _selected.Account.UserId);
            if (info == null) { SetStatus("Failed to fetch details."); return; }
            MessageBox.Show(
                $"Username:       {info["username"]}\n" +
                $"Display Name:   {info["displayName"]}\n" +
                $"Robux:          R$ {info["robux"]}\n" +
                $"Email:          {info["email"]} (verified: {info["emailVerified"]})\n" +
                $"Account Created:{info["created"]}\n" +
                $"Banned:         {info["isBanned"]}",
                $"Details — {_selected.DisplayName}",
                MessageBoxButton.OK, MessageBoxImage.Information);
            SetStatus("Details loaded.");
        }

        private async void RefreshAccount_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            SetStatus("Refreshing…");
            try
            {
                string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
                var (userId, username, displayName, avatarUrl) =
                    await _api.GetAccountInfoAsync(cookie);
                long robux = await _api.GetRobuxAsync(cookie);
                var a = _selected.Account;
                a.UserId      = userId;
                a.Username    = username;
                a.DisplayName = displayName;
                a.AvatarUrl   = avatarUrl;
                a.Robux       = robux;
                StorageService.SaveAccounts(_accounts);
                RefreshList(SearchBox.Text);
                PopulateDetail(a);
                SetStatus("Refreshed.");
            }
            catch (Exception ex) { SetStatus("Refresh failed."); MessageBox.Show(ex.Message); }
        }

        private async void LogoutOtherSessions_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            if (MessageBox.Show(
                    "This logs out all other sessions for this account. Continue?",
                    "Confirm", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus("Logging out other sessions…");
            bool ok = await _api.LogOutOtherSessionsAsync(cookie);
            SetStatus(ok ? "Done — other sessions logged out." : "Failed.");
        }

        // ── Avatar tools ──────────────────────────────────────────────────────

        private async void LoadOutfits_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            SetStatus("Loading outfits…");
            try
            {
                var list = await _api.GetOutfitsAsync(_selected.Account.UserId);
                var outfits = list
                    .Select(o => new OutfitInfo(o["id"]?.Value<long>() ?? 0, o["name"]?.Value<string>() ?? "Outfit"))
                    .ToList();
                OutfitCombo.ItemsSource   = outfits;
                OutfitCombo.SelectedIndex = outfits.Count > 0 ? 0 : -1;
                SetStatus($"Loaded {outfits.Count} outfit(s).");
            }
            catch (Exception ex) { SetStatus("Failed to load outfits."); MessageBox.Show(ex.Message); }
        }

        private async void ApplyOutfit_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            if (OutfitCombo.SelectedItem is not OutfitInfo outfit)
            {
                MessageBox.Show("Load outfits first and select one.", "Apply Outfit",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetStatus($"Fetching outfit '{outfit.Name}'…");
            try
            {
                string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
                string? json = await _api.GetOutfitDetailsAsync(outfit.Id);
                if (json == null) { SetStatus("Failed to fetch outfit details."); return; }
                await _api.SetAvatarAsync(cookie, json);
                SetStatus($"Applied outfit '{outfit.Name}'.");
            }
            catch (Exception ex) { SetStatus("Failed to apply outfit."); MessageBox.Show(ex.Message); }
        }

        private async void CopyAvatar_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            SetStatus("Copying avatar JSON…");
            try
            {
                string? json = await _api.GetAvatarJsonAsync(_selected.Account.UserId);
                if (json == null) { SetStatus("No avatar data returned."); return; }
                Clipboard.SetText(json);
                SetStatus("Avatar JSON copied to clipboard.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        private async void PasteAvatar_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show("Clipboard is empty — copy an avatar JSON first.",
                    "Paste Avatar", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // Validate it's parseable JSON before sending
            try { JToken.Parse(text); }
            catch { MessageBox.Show("Clipboard content is not valid JSON.", "Paste Avatar",
                        MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            SetStatus("Applying avatar from clipboard…");
            try
            {
                string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
                await _api.SetAvatarAsync(cookie, text);
                SetStatus("Avatar applied.");
            }
            catch (Exception ex) { SetStatus("Failed to apply avatar."); MessageBox.Show(ex.Message); }
        }

        // ── Account modification ──────────────────────────────────────────────

        private async void SetDisplayName_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string newName = SetDisplayNameBox.Text.Trim();
            if (string.IsNullOrEmpty(newName)) return;
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Setting display name to '{newName}'…");
            try
            {
                await _api.SetDisplayNameAsync(cookie, _selected.Account.UserId, newName);
                _selected.Account.DisplayName = newName;
                StorageService.SaveAccounts(_accounts);
                PopulateDetail(_selected.Account);
                SetDisplayNameBox.Clear();
                SetStatus("Display name updated.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        private async void ChangeEmail_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string newEmail  = ChangeEmailNewBox.Text.Trim();
            string password  = ChangeEmailPassBox.Password;
            if (string.IsNullOrEmpty(newEmail) || string.IsNullOrEmpty(password))
            {
                MessageBox.Show("Fill in both the new email and account password.",
                    "Change Email", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus("Changing email…");
            try
            {
                bool ok = await _api.ChangeEmailAsync(cookie, password, newEmail);
                SetStatus(ok ? $"Email change requested — check '{newEmail}' for a verification link."
                             : "Email change failed.");
                if (ok) { ChangeEmailNewBox.Clear(); ChangeEmailPassBox.Clear(); }
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        private async void SetFollowPrivacy_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string value = (FollowPrivacyCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)
                           ?.Content?.ToString() ?? "AllUsers";
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Setting follow privacy to '{value}'…");
            try
            {
                await _api.SetFollowPrivacyAsync(cookie, value);
                SetStatus($"Follow privacy set to '{value}'.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        private async void SendFriendRequest_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string raw = FriendRequestBox.Text.Trim();
            if (!long.TryParse(raw, out long targetId))
            {
                MessageBox.Show("Enter a numeric Roblox User ID.", "Send Friend Request",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Sending friend request to user {targetId}…");
            try
            {
                await _api.SendFriendRequestAsync(cookie, targetId);
                FriendRequestBox.Clear();
                SetStatus("Friend request sent.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        // ── PIN & security ────────────────────────────────────────────────────

        private async void UnlockPin_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string pin = UnlockPinBox.Password;
            if (pin.Length != 4 || !pin.All(char.IsDigit))
            {
                MessageBox.Show("PIN must be exactly 4 digits.", "Unlock PIN",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus("Unlocking PIN…");
            try
            {
                bool ok = await _api.UnlockPinAsync(cookie, pin);
                UnlockPinBox.Clear();
                SetStatus(ok ? "PIN unlocked for this session." : "PIN unlock failed — wrong PIN?");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        private async void UnblockAll_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            if (MessageBox.Show(
                    $"Unblock all users on {_selected.DisplayName}?\n\nThis cannot be undone.",
                    "Unblock All", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus("Unblocking all users…");
            var progress = new Progress<string>(msg => SetStatus(msg));
            try
            {
                int count = await _api.UnblockAllAsync(cookie, progress);
                SetStatus($"Done — unblocked {count} user(s).");
            }
            catch (Exception ex) { SetStatus("Unblock failed."); MessageBox.Show(ex.Message); }
        }

        // ── Server browser ────────────────────────────────────────────────────

        private async void BrowseServers_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(PlaceIdSearchBox.Text.Trim(), out long placeId))
            {
                MessageBox.Show("Enter a valid Place ID.", "Invalid",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SetStatus("Fetching servers…");
            var data = await _api.GetServersAsync(placeId);
            var servers = data.Select(s => new ServerViewModel
            {
                Id         = s["id"]?.Value<string>() ?? "",
                Playing    = s["playing"]?.Value<int>() ?? 0,
                MaxPlayers = s["maxPlayers"]?.Value<int>() ?? 0,
                Ping       = s["ping"]?.Value<int>() ?? 0
            }).ToList();
            ServerGrid.ItemsSource = servers;
            SetStatus($"Found {servers.Count} servers.");
        }

        private async void JoinServer_Click(object sender, RoutedEventArgs e)
        {
            if (AccountSelectorCombo.SelectedItem is not AccountViewModel vm)
            {
                MessageBox.Show("Select an account to join with.", "Required",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!long.TryParse(PlaceIdSearchBox.Text.Trim(), out long placeId)) return;
            string jobId  = ((Button)sender).Tag?.ToString() ?? "";
            string cookie = EncryptionService.Decrypt(vm.Account.EncryptedCookie);
            SetStatus($"Joining with {vm.DisplayName}…");
            try
            {
                if (_settings.MultiInstanceEnabled) MultiInstanceService.StartMutexWatcher();
                await _api.LaunchGameAsync(cookie, placeId, jobId);
                SetStatus("Launched.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        // ── Settings ──────────────────────────────────────────────────────────

        private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            string theme = ((ComboBoxItem)ThemeCombo.SelectedItem).Content.ToString()!;
            _settings.Theme = theme;
            App.ApplyTheme(theme);
            StorageService.SaveSettings(_settings);
        }

        private void ServerSettings_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            _settings.ServerEnabled      = ServerEnabledCheck.IsChecked == true;
            _settings.GetCookieEnabled   = GetCookieCheck.IsChecked == true;
            _settings.GetAccountsEnabled = GetAccountsCheck.IsChecked == true;
            if (int.TryParse(PortBox.Text, out int port))   _settings.ServerPort  = port;
            if (int.TryParse(LaunchDelayBox.Text, out int d)) _settings.LaunchDelay = d;
            if (_settings.ServerEnabled) _server.Start(_settings.ServerPort, _settings.ServerToken);
            else _server.Stop();
            StorageService.SaveSettings(_settings);
        }

        private void ServerSettings_Changed_Text(object sender, TextChangedEventArgs e) =>
            ServerSettings_Changed(sender, new RoutedEventArgs());

        private void OpenWebsite_Click(object sender, RoutedEventArgs e) =>
            Process.Start(new ProcessStartInfo(_settings.Website) { UseShellExecute = true });

        private void OpenDiscord_Click(object sender, RoutedEventArgs e) =>
            Process.Start(new ProcessStartInfo(_settings.DiscordInvite) { UseShellExecute = true });

        // ── Password management ───────────────────────────────────────────────

        private void SetPassword_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SetPasswordDialog(_settings, PasswordDialogMode.Set) { Owner = this };
            if (dlg.ShowDialog() == true) UpdatePasswordButtons();
        }
        private void ChangePassword_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SetPasswordDialog(_settings, PasswordDialogMode.Change) { Owner = this };
            if (dlg.ShowDialog() == true) UpdatePasswordButtons();
        }
        private void RemovePassword_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SetPasswordDialog(_settings, PasswordDialogMode.Remove) { Owner = this };
            if (dlg.ShowDialog() == true) UpdatePasswordButtons();
        }
        private void UpdatePasswordButtons()
        {
            bool has = _settings.PasswordEnabled;
            SetPasswordBtn.Visibility    = has ? Visibility.Collapsed : Visibility.Visible;
            ChangePasswordBtn.Visibility = has ? Visibility.Visible   : Visibility.Collapsed;
            RemovePasswordBtn.Visibility = has ? Visibility.Visible   : Visibility.Collapsed;
            SetStatus(has ? "Password lock enabled." : "Password lock removed.");
        }

        // ── Saved Servers ─────────────────────────────────────────────────────

        private void RefreshSavedServerList() =>
            SavedServerList.ItemsSource = _savedServers.ToList();

        private void AddSavedServer_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new InputDialog("Add Server", "Enter a name for this server:") { Owner = this };
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Value)) return;
            var dlgPlace = new InputDialog("Place ID", "Enter the Place ID:") { Owner = this };
            if (dlgPlace.ShowDialog() != true || !long.TryParse(dlgPlace.Value, out long placeId)) return;

            _savedServers.Add(new Models.SavedServer { Name = dlg.Value, PlaceId = placeId, JoinMode = "Any" });
            StorageService.SaveSavedServers(_savedServers);
            RefreshSavedServerList();
        }

        private void RemoveSavedServer_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is not Models.SavedServer sv) return;
            _savedServers.Remove(sv);
            StorageService.SaveSavedServers(_savedServers);
            RefreshSavedServerList();
        }

        private async void ParseShareLink_Click(object sender, RoutedEventArgs e)
        {
            string url = ShareLinkBox.Text.Trim();
            if (string.IsNullOrEmpty(url)) return;

            string? code = RobloxApiService.ParseShareLink(url);
            if (code == null) { SetStatus("Could not parse share link."); return; }

            SetStatus("Resolving share link…");
            var result = await _api.ResolveShareLinkAsync(code);

            long   placeId    = result?.placeId    ?? 0;
            string accessCode = result?.accessCode ?? code;

            if (placeId == 0)
            {
                // Fallback: ask user for place ID if API resolve fails
                var dlg = new InputDialog("Place ID", "Enter the Place ID for this private server:") { Owner = this };
                if (dlg.ShowDialog() != true || !long.TryParse(dlg.Value, out placeId)) return;
            }

            var nameDlg = new InputDialog("Server Name", "Name this saved server:") { Owner = this };
            if (nameDlg.ShowDialog() != true || string.IsNullOrEmpty(nameDlg.Value)) return;

            _savedServers.Add(new Models.SavedServer
            {
                Name       = nameDlg.Value,
                PlaceId    = placeId,
                AccessCode = accessCode,
                JoinMode   = "Private"
            });
            StorageService.SaveSavedServers(_savedServers);
            RefreshSavedServerList();
            ShareLinkBox.Clear();
            SetStatus($"Saved private server '{nameDlg.Value}'.");
        }

        private async void JoinAllSaved_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is not Models.SavedServer sv) return;
            if (!int.TryParse(MultiDelayBox.Text, out int delay)) delay = 8;

            string? jobId    = sv.ServerId;
            string? vipCode  = sv.AccessCode;

            if (sv.JoinMode == "Lowest")
            {
                SetStatus("Finding lowest pop server…");
                jobId = await _api.GetLowestPopServerIdAsync(sv.PlaceId);
            }
            else if (sv.JoinMode == "RandomLow")
            {
                SetStatus("Finding random low pop server…");
                jobId = await _api.GetRandomLowPopServerIdAsync(sv.PlaceId);
            }

            await RunMultiLaunch(_filtered.ToList(), sv.PlaceId, jobId, vipCode, delay);
        }

        // ── Presence hub ──────────────────────────────────────────────────────

        private async void RefreshPresence_Click(object sender, RoutedEventArgs e) =>
            await RefreshPresenceAsync();

        private async Task RefreshPresenceAsync()
        {
            if (_accounts.Count == 0) return;
            SetStatus("Fetching presence…");

            var userIds = _accounts.Select(a => a.UserId).Where(id => id > 0).ToArray();
            var data    = await _api.GetPresencesAsync(userIds);
            var presences = data["userPresences"] as Newtonsoft.Json.Linq.JArray;

            var vms = _accounts.Select(a =>
            {
                var p = presences?.FirstOrDefault(x => x["userId"]?.Value<long>() == a.UserId);
                int type     = p?["userPresenceType"]?.Value<int>() ?? 0;
                string game  = p?["lastLocation"]?.Value<string>() ?? "";
                long placeId = p?["placeId"]?.Value<long>() ?? 0;
                string? jobId = p?["gameId"]?.Value<string>();

                string status = type switch
                {
                    2 => $"In Game — {game}",
                    1 => "Online",
                    _ => "Offline"
                };

                return new PresenceViewModel
                {
                    Account     = a,
                    DisplayName = string.IsNullOrEmpty(a.Alias) ? a.Username : a.Alias,
                    AvatarUrl   = a.AvatarUrl,
                    StatusText  = status,
                    PlaceId     = placeId,
                    JobId       = jobId,
                    JoinVisible = type == 2 && placeId > 0 ? "Visible" : "Collapsed"
                };
            }).ToList();

            PresenceList.ItemsSource = vms;
            SetStatus($"Presence updated — {vms.Count(v => v.JoinVisible == "Visible")} in game.");
        }

        private async void JoinPresence_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is not PresenceViewModel pvm) return;
            if (_selected == null)
            {
                MessageBox.Show("Select which account to join with from the Accounts list.",
                    "Select Account", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string cookie = EncryptionService.Decrypt(_selected.Account.EncryptedCookie);
            SetStatus($"Joining {pvm.DisplayName}'s server with {_selected.DisplayName}…");
            try
            {
                if (_settings.MultiInstanceEnabled) MultiInstanceService.StartMutexWatcher();
                await _api.LaunchGameAsync(cookie, pvm.PlaceId, pvm.JobId);
                SetStatus("Launched.");
            }
            catch (Exception ex) { SetStatus("Failed."); MessageBox.Show(ex.Message); }
        }

        // ── Multi-instance settings ───────────────────────────────────────────

        private void MultiInstance_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            _settings.MultiInstanceEnabled = MultiInstanceCheck.IsChecked == true;
            StorageService.SaveSettings(_settings);
        }

        private void CheckActive_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            _settings.CheckActiveBeforeLaunch = CheckActiveCheck.IsChecked == true;
            StorageService.SaveSettings(_settings);
        }

        private void CaptchaApiKey_Changed(object sender, TextChangedEventArgs e) { }

        private void SaveCaptchaKey_Click(object sender, RoutedEventArgs e)
        {
            _settings.CaptchaApiKey = CaptchaApiKeyBox.Text.Trim();
            if (FindName("CaptchaProviderCombo") is System.Windows.Controls.ComboBox providerCombo &&
                providerCombo.SelectedItem is System.Windows.Controls.ComboBoxItem provItem)
                _settings.CaptchaProvider = provItem.Content?.ToString() ?? "NoCaptcha AI";
            StorageService.SaveSettings(_settings);
            SetStatus("Captcha settings saved.");
        }

        // ── Instances page ────────────────────────────────────────────────────

        private void RefreshInstanceList()
        {
            var procs = MultiInstanceService.GetRunningInstances();
            InstanceGrid.ItemsSource = procs.Select(p =>
            {
                try
                {
                    return new InstanceViewModel
                    {
                        Pid       = p.Id,
                        Name      = p.ProcessName,
                        StartTime = p.StartTime.ToString("HH:mm:ss"),
                        Memory    = $"{p.WorkingSet64 / 1024 / 1024} MB"
                    };
                }
                catch
                {
                    return new InstanceViewModel { Pid = p.Id, Name = p.ProcessName };
                }
            }).ToList();
            InstanceCountText.Text = $"{procs.Length} instance{(procs.Length == 1 ? "" : "s")} running";
            DiscordRpcService.Update(_accounts.Count, procs.Length);
        }

        private void AntiAfk_Checked(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(AfkIntervalBox.Text, out int interval)) interval = 60;
            AntiAfkService.Start(interval);
            AntiAfkStatusText.Text = $"On — pressing Space in each instance every ~{interval}s";
            SetStatus("Anti-AFK enabled.");
        }

        private void AntiAfk_Unchecked(object sender, RoutedEventArgs e)
        {
            AntiAfkService.Stop();
            AntiAfkStatusText.Text = "Off — instances will idle-kick after ~20 min";
            SetStatus("Anti-AFK disabled.");
        }

        private void Hot_Click(object sender, RoutedEventArgs e)
        {
            const int vk = 0x31; // VK_1
            var procs = Services.MultiInstanceService.GetRunningInstances();
            int sent  = 0;
            foreach (var p in procs)
            {
                try
                {
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    Services.MultiInstanceService.SendKeyToWindow(hwnd, vk);
                    sent++;
                }
                catch { }
            }
            string label = HotLabelBox.Text.Trim();
            string item  = string.IsNullOrEmpty(label) ? "slot 1" : $"'{label}'";
            SetStatus($"HOT! Used {item} on {sent} instance{(sent == 1 ? "" : "s")}.");
        }

        private void HotLabelBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            string label = HotLabelBox.Text.Trim();
            HotLabelText.Text = string.IsNullOrEmpty(label)
                ? "Slot 1 — your featured hotbar item"
                : $"Slot 1 — {label}";
        }

        private void Hotbar_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.Button btn) return;
            int slot = int.Parse((string)btn.Tag);
            int vk   = 0x30 + slot; // VK_1=0x31 … VK_9=0x39
            var procs = Services.MultiInstanceService.GetRunningInstances();
            int sent  = 0;
            foreach (var p in procs)
            {
                try
                {
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    Services.MultiInstanceService.SendKeyToWindow(hwnd, vk);
                    sent++;
                }
                catch { }
            }
            SetStatus($"Hotbar slot {slot}: sent to {sent} instance{(sent == 1 ? "" : "s")}.");
        }

        private void HoverboardSend_Click(object sender, RoutedEventArgs e)
        {
            string raw = HoverboardKeyBox.Text.Trim().ToUpper();
            if (raw.Length != 1)
            {
                SetStatus("Hoverboard: enter a single key (e.g. E, Z, 1).");
                return;
            }
            int vk = raw[0]; // A-Z: VK = uppercase ASCII value. 0-9: VK = digit ASCII.
            var procs = Services.MultiInstanceService.GetRunningInstances();
            int sent = 0;
            foreach (var p in procs)
            {
                try
                {
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    Services.MultiInstanceService.SendKeyToWindow(hwnd, vk);
                    sent++;
                }
                catch { }
            }
            HoverboardStatusText.Text = sent > 0
                ? $"Sent '{raw}' to {sent} instance{(sent == 1 ? "" : "s")} — hoverboard toggled"
                : "No running instances found";
            SetStatus($"Hoverboard: sent '{raw}' to {sent} instance{(sent == 1 ? "" : "s")}.");
        }

        private void CascadeInstances_Click(object sender, RoutedEventArgs e)
        {
            int count = WindowTilerService.CascadeInstances();
            SetStatus(count > 0 ? $"Cascaded {count} Roblox window(s)." : "No running Roblox instances found.");
            RefreshInstanceList();
            RefreshWindowLayoutText();
        }

        // ── Macro Studio ──────────────────────────────────────────────────────

        private bool EnsureLeadWindowReady()
        {
            if (WindowLayoutService.GetLeadWindow() != null) return true;
            MessageBox.Show(
                "No Roblox windows.\n\n1. Launch accounts\n2. CASCADE\n3. Record on the top-left tab",
                "Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private int GetStepCount()
        {
            if (StepCountCombo.SelectedItem is ComboBoxItem item &&
                int.TryParse(item.Content?.ToString(), out int n))
                return Math.Clamp(n, 1, 10);
            return 5;
        }

        private void RecordSession_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureLeadWindowReady()) return;

            string name = SessionCombo.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("Type a session name (e.g. tp_spawn, mailbox_walk).",
                    "Record", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var session = MacroStorageService.GetOrCreateSession(_macroLibrary, name);
            int steps   = GetStepCount();
            int delay   = int.TryParse(StepDelayBox.Text, out int d) ? d : 400;

            session.Steps.Clear();
            session.StepDelayMs = delay;
            WindowState = WindowState.Minimized;

            for (int i = 1; i <= steps; i++)
            {
                var step = CapturePointDialog.Capture(this,
                    $"Step {i} of {steps} — hover on the TOP-LEFT Roblox tab…");
                if (step == null)
                {
                    WindowState = WindowState.Normal;
                    AutomationStatusText.Text = $"Stopped at step {i}. Keep cursor inside the game window.";
                    return;
                }
                step.Label = $"Step {i}";
                session.Steps.Add(step);
                if (i < steps)
                    session.Steps.Add(new MacroStep { Kind = MacroStepKind.Delay, DelayMs = delay });
            }

            session.Calibrated = true;
            session.SpeedMultiplier = SpeedSlider.Value;
            MacroStorageService.Save(_macroLibrary);
            WindowState = WindowState.Normal;
            Activate();
            RefreshMacroCombos();
            SessionCombo.SelectedItem = session;
            AutomationStatusText.Text =
                $"Recorded \"{session.Name}\". F7 / PLAY ALL runs it on every tab.";
            SetStatus($"Saved: {session.Name}");
        }

        private async void PlaySession_Click(object sender, RoutedEventArgs e)
        {
            var session = GetCurrentSession();
            if (session == null || session.Steps.Count == 0)
            {
                MessageBox.Show("RECORD a session first (F6).", "Play",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            session.SpeedMultiplier = SpeedSlider.Value;
            int loops = int.TryParse(LoopCountBox.Text, out int l) ? Math.Max(1, l) : 1;
            bool forever = LoopForeverToggle.IsChecked == true;

            _automationCts?.Cancel();
            _automationCts = new CancellationTokenSource();
            var progress = new Progress<string>(msg => AutomationStatusText.Text = msg);

            var (count, err) = await GameAutomationService.PlaySessionAsync(
                session, loops, forever, 200, progress, _automationCts.Token);

            if (!string.IsNullOrEmpty(err))
            {
                AutomationStatusText.Text = err;
                MessageBox.Show(err, "Play", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AutomationStatusText.Text = $"Done — \"{session.Name}\" on {count} window(s).";
            SetStatus("Macro finished.");
        }

        private void StopSession_Click(object sender, RoutedEventArgs e)
        {
            _automationCts?.Cancel();
            AutomationStatusText.Text = "Stopped (F8).";
            SetStatus("Macro stopped.");
        }

        private void RecordGemTier_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureLeadWindowReady()) return;
            if (GemTierCombo.SelectedItem is not GameMacro tier)
            {
                MessageBox.Show("Pick a gem tier first.", "Gem tier",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            WindowState = WindowState.Minimized;
            var step = CapturePointDialog.Capture(this,
                $"Hover the {tier.Name} button in the mailbox…");
            WindowState = WindowState.Normal;
            Activate();

            if (step == null) return;
            tier.Steps.Clear();
            tier.Steps.Add(step);
            tier.Calibrated = true;
            MacroStorageService.Save(_macroLibrary);
            MailboxStatusText.Text = $"Saved {tier.Name} button.";
        }

        private async void MailboxSendAll_Click(object sender, RoutedEventArgs e)
        {
            string user = MailboxRecipientBox.Text.Trim();
            if (GemTierCombo.SelectedItem is not GameMacro gem)
            {
                MessageBox.Show("Select and record a gem tier button first.",
                    "Mailbox", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _automationCts?.Cancel();
            _automationCts = new CancellationTokenSource();
            var progress = new Progress<string>(msg => MailboxStatusText.Text = msg);

            var (count, err) = await MailboxService.SendGemsFromAllAsync(
                _macroLibrary, user, gem.Id, progress, _automationCts.Token);

            if (!string.IsNullOrEmpty(err))
            {
                MailboxStatusText.Text = err;
                MessageBox.Show(err, "Mailbox", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MailboxStatusText.Text = $"Sent from {count} account(s) to {user}.";
            SetStatus("Mailbox done.");
        }

        private void RefreshInstances_Click(object sender, RoutedEventArgs e)
        {
            RefreshInstanceList();
            RefreshWindowLayoutText();
        }

        private void KillInstance_Click(object sender, RoutedEventArgs e)
        {
            if (InstanceGrid.SelectedItem is not InstanceViewModel vm) return;
            MultiInstanceService.KillInstance(vm.Pid);
            SetStatus($"Killed PID {vm.Pid}.");
            RefreshInstanceList();
        }

        private void KillAllInstances_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "Kill ALL running Roblox instances?", "Confirm",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            MultiInstanceService.KillAllInstances();
            SetStatus("All Roblox instances killed.");
            RefreshInstanceList();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void SetStatus(string msg) =>
            Dispatcher.InvokeAsync(() => StatusText.Text = msg);
    }
}
