using System;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class UpdateDialog : Window
    {
        private readonly UpdateInfo _info;
        private bool _updating;

        public UpdateDialog(UpdateInfo info)
        {
            _info = info;
            InitializeComponent();
            Loaded += (_, _) => Populate();
        }

        private void Populate()
        {
            VersionLine.Text    = $"New version: {_info.Version}  (current: {UpdaterService.CurrentVersion})";
            ChangelogText.Text  = string.IsNullOrWhiteSpace(_info.Changelog) ? "No changelog provided." : _info.Changelog;

            if (_info.IsMandatory)
            {
                MandatoryBadge.Visibility = Visibility.Visible;
                LaterBtn.IsEnabled        = false;
                CloseBtn.IsEnabled        = false;
            }
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_info.DownloadUrl))
            {
                ShowStatus("No download URL available. Please update manually from guiltyhub.lol.");
                return;
            }

            _updating = true;
            UpdateBtn.IsEnabled = false;
            LaterBtn.IsEnabled  = false;
            CloseBtn.IsEnabled  = false;
            ProgressBar.Visibility = Visibility.Visible;

            try
            {
                ShowStatus("Downloading update…");
                var progress = new Progress<double>(p =>
                    Dispatcher.Invoke(() => ProgressBar.Value = p * 100));

                await UpdaterService.ApplyUpdateAsync(
                    _info.DownloadUrl,
                    silent:   UpdaterService.AutoUpdateEnabled,
                    progress: progress);
                // App shuts down inside ApplyUpdateAsync
            }
            catch (Exception ex)
            {
                ShowStatus($"Update failed: {ex.Message}");
                UpdateBtn.IsEnabled = true;
                LaterBtn.IsEnabled  = !_info.IsMandatory;
                CloseBtn.IsEnabled  = !_info.IsMandatory;
                ProgressBar.Visibility = Visibility.Collapsed;
                _updating = false;
            }
        }

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            if (_info.IsMandatory || _updating) return;
            DialogResult = false;
            Close();
        }

        private void ShowStatus(string msg)
        {
            StatusText.Text       = msg;
            StatusText.Visibility = Visibility.Visible;
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    }
}
