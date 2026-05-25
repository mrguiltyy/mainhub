using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class StoreDialog : Window
    {
        // ── Config ─────────────────────────────────────────────────────────────
        private const string StoreUrl   = "https://pro-zen-scripts.sellhub.cx/";
        // Detect purchase completion: SellHub redirects here after a successful order
        private const string SuccessUrl = "guiltyhub.lol/checkout/success";

        // ── State ──────────────────────────────────────────────────────────────
        private DispatcherTimer? _pollTimer;
        private string           _planAtOpen = "";
        private bool             _vipGranted;

        public StoreDialog()
        {
            InitializeComponent();
            _planAtOpen = SupabaseAuthService.Plan;
        }

        // ── Startup ────────────────────────────────────────────────────────────
        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await Browser.EnsureCoreWebView2Async();

                Browser.CoreWebView2.NavigationStarting   += OnNavigationStarting;
                Browser.CoreWebView2.NavigationCompleted  += OnNavigationCompleted;
                Browser.CoreWebView2.DocumentTitleChanged += OnTitleChanged;

                Browser.CoreWebView2.Navigate(StoreUrl);

                // If the user is logged in, poll for VIP grant every 5 seconds
                if (SupabaseAuthService.IsLoggedIn)
                {
                    CheckVipBtn.Visibility = Visibility.Visible;
                    StartVipPoll();
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Browser failed to load: {ex.Message}");
                LoadingOverlay.Visibility = System.Windows.Visibility.Collapsed;
            }
        }

        // ── Navigation events ──────────────────────────────────────────────────
        private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                UrlBar.Text          = e.Uri;
                LoadingOverlay.Visibility = Visibility.Visible;
                BackBtn.IsEnabled    = Browser.CoreWebView2.CanGoBack;
            });
        }

        private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                string url = Browser.Source?.AbsoluteUri ?? "";
                UrlBar.Text = url;
                LoadingOverlay.Visibility = Visibility.Collapsed;
                BackBtn.IsEnabled         = Browser.CoreWebView2.CanGoBack;

                // Detected checkout success page — trigger an immediate VIP check
                if (url.Contains(SuccessUrl, StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus("Purchase detected! Checking VIP status…");
                    _ = CheckForVipAsync(delayMs: 3000); // wait 3s for webhook to fire
                }
            });
        }

        private void OnTitleChanged(object? sender, object e)
        {
            // Keep our own window title static; ignore the page title
        }

        // ── VIP polling ────────────────────────────────────────────────────────
        private void StartVipPoll()
        {
            _pollTimer          = new DispatcherTimer();
            _pollTimer.Interval = TimeSpan.FromSeconds(5);
            _pollTimer.Tick    += async (_, _) => await CheckForVipAsync();
            _pollTimer.Start();
        }

        private async System.Threading.Tasks.Task CheckForVipAsync(int delayMs = 0)
        {
            if (_vipGranted || !SupabaseAuthService.IsLoggedIn) return;

            if (delayMs > 0)
                await System.Threading.Tasks.Task.Delay(delayMs);

            await SupabaseAuthService.LoadProfileAsync();

            Dispatcher.Invoke(() =>
            {
                // Check if plan upgraded since we opened the store
                if (SupabaseAuthService.Plan == "vip" && _planAtOpen != "vip")
                {
                    _vipGranted = true;
                    _pollTimer?.Stop();
                    ShowVipSuccess();
                }
            });
        }

        private void ShowVipSuccess()
        {
            _pollTimer?.Stop();
            VipSuccessOverlay.Visibility = Visibility.Visible;

            // Notify MainWindow to update its account UI
            if (Owner is MainWindow mw)
                mw.UpdateAccountUI();
        }

        // ── Button handlers ────────────────────────────────────────────────────
        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (Browser.CoreWebView2?.CanGoBack == true)
                Browser.CoreWebView2.GoBack();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) =>
            Browser.CoreWebView2?.Reload();

        private void OpenExternal_Click(object sender, RoutedEventArgs e)
        {
            string url = Browser.Source?.AbsoluteUri ?? StoreUrl;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private async void CheckVip_Click(object sender, RoutedEventArgs e)
        {
            if (!SupabaseAuthService.IsLoggedIn)
            {
                SetStatus("Sign in first to check your VIP status.");
                return;
            }

            CheckVipBtn.IsEnabled = false;
            SetStatus("Checking VIP status…");

            await SupabaseAuthService.LoadProfileAsync();

            if (SupabaseAuthService.Plan == "vip")
            {
                if (_planAtOpen != "vip")
                {
                    _vipGranted = true;
                    _pollTimer?.Stop();
                    ShowVipSuccess();
                }
                else
                {
                    SetStatus("✓ You're already VIP!");
                }
            }
            else
            {
                SetStatus("Not VIP yet — complete your purchase, then check again.");
            }

            await System.Threading.Tasks.Task.Delay(2000);
            CheckVipBtn.IsEnabled = true;
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState.Minimized;

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            _pollTimer?.Stop();
            Close();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _pollTimer?.Stop();
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        private void SetStatus(string msg) =>
            Dispatcher.Invoke(() => StatusText.Text = msg);
    }
}
