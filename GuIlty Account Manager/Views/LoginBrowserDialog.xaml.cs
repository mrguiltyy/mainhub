using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace GuIltyAccountManager.Views
{
    public partial class LoginBrowserDialog : Window
    {
        private readonly string  _username;
        private readonly string  _password;
        private DispatcherTimer? _pollTimer;
        private bool             _done;

        public string? Cookie { get; private set; }

        public LoginBrowserDialog(string username, string password)
        {
            InitializeComponent();
            _username = username;
            _password = password;
            Title     = $"Login — {username}";
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await Browser.EnsureCoreWebView2Async();
                Browser.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                Browser.CoreWebView2.Navigate("https://www.roblox.com/login");

                // Poll every second for the cookie from a successful login
                _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _pollTimer.Tick += PollForCookie;
                _pollTimer.Start();

                // Show manual fallback button after 10 seconds in case auto-detect misses
                var showTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                showTimer.Tick += (s, _) => { CaptureBtn.Visibility = Visibility.Visible; ((DispatcherTimer)s!).Stop(); };
                showTimer.Start();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Browser failed to start: {ex.Message}";
            }
        }

        private async void OnNavigationCompleted(
            object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (_done) return;

            string url = Browser.Source?.AbsoluteUri ?? "";
            if (!url.Contains("roblox.com/login")) return;

            StatusText.Text = "Waiting for login page to render…";

            // Roblox is a React SPA — the form elements don't exist the moment
            // NavigationCompleted fires. Retry for up to 5 seconds (10 × 500 ms).
            string js = $@"
(function tryFill(attempts) {{
    var user = document.getElementById('login-username')
            || document.querySelector('input[autocomplete=""username""]')
            || document.querySelector('input[type=""text""]');
    var pass = document.getElementById('login-password')
            || document.querySelector('input[type=""password""]');

    if (!user || !pass) {{
        if (attempts > 0) {{ setTimeout(function() {{ tryFill(attempts - 1); }}, 500); }}
        return;
    }}

    function fill(el, val) {{
        var setter = Object.getOwnPropertyDescriptor(
            window.HTMLInputElement.prototype, 'value').set;
        setter.call(el, val);
        el.dispatchEvent(new Event('input',  {{ bubbles: true }}));
        el.dispatchEvent(new Event('change', {{ bubbles: true }}));
    }}

    fill(user, {EscapeJs(_username)});
    fill(pass,  {EscapeJs(_password)});
}})(10);";

            await Browser.CoreWebView2.ExecuteScriptAsync(js);
            StatusText.Text = "Credentials filled — solve any captcha, then click Log In";
        }

        private async void PollForCookie(object? sender, EventArgs e)
        {
            if (_done) return;
            try
            {
                var cookie = await TryGetRobloSecurityAsync();
                if (cookie == null) return;

                _done  = true;
                Cookie = cookie;
                _pollTimer?.Stop();

                StatusText.Text = "Logged in! Closing…";
                await System.Threading.Tasks.Task.Delay(600);
                Dispatcher.Invoke(() => { DialogResult = true; Close(); });
            }
            catch { }
        }

        private async void Capture_Click(object sender, RoutedEventArgs e)
        {
            if (_done) return;
            StatusText.Text = "Checking for session cookie…";
            try
            {
                var cookie = await TryGetRobloSecurityAsync();
                if (cookie != null)
                {
                    _done  = true;
                    Cookie = cookie;
                    _pollTimer?.Stop();
                    StatusText.Text = "Logged in! Closing…";
                    await System.Threading.Tasks.Task.Delay(400);
                    DialogResult = true;
                    Close();
                }
                else
                {
                    StatusText.Text = "No session cookie found yet — make sure you're fully logged in.";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error reading cookie: {ex.Message}";
            }
        }

        private async System.Threading.Tasks.Task<string?> TryGetRobloSecurityAsync()
        {
            // Try both www and apex domain — WebView2 scoping varies
            foreach (var uri in new[] { "https://www.roblox.com", "https://roblox.com" })
            {
                var cookies = await Browser.CoreWebView2.CookieManager.GetCookiesAsync(uri);
                var match = cookies.FirstOrDefault(c =>
                    c.Name == ".ROBLOSECURITY" &&
                    !string.IsNullOrEmpty(c.Value) &&
                    c.Value.Length > 50);
                if (match != null) return match.Value;
            }
            return null;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _pollTimer?.Stop();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        // Wrap a string as a JS single-quoted string literal
        private static string EscapeJs(string s) =>
            "'" + Regex.Replace(s, @"(['\\])", "\\$1") + "'";
    }
}
