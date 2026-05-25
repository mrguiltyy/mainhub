using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;

namespace GuIltyAccountManager.Views
{
    public class ActiveSessionItem
    {
        public string DisplayName { get; }
        public string AvatarUrl   { get; }
        public string Location    { get; }

        public ActiveSessionItem(RobloxAccount account, string location)
        {
            DisplayName = string.IsNullOrEmpty(account.Alias) ? account.Username : account.Alias;
            AvatarUrl   = account.AvatarUrl;
            Location    = location;
        }
    }

    public enum ActiveSessionAction { Cancel, LaunchAnyway, SkipActive }

    public partial class ActiveSessionsDialog : Window
    {
        public ActiveSessionAction Action { get; private set; } = ActiveSessionAction.Cancel;

        public ActiveSessionsDialog(
            IEnumerable<(RobloxAccount account, string location)> activeSessions,
            bool showSkipButton = false)
        {
            InitializeComponent();

            var items = new List<ActiveSessionItem>();
            foreach (var (account, location) in activeSessions)
                items.Add(new ActiveSessionItem(account, location));
            ActiveList.ItemsSource = items;

            if (showSkipButton)
            {
                SkipActiveBtn.Visibility = Visibility.Visible;
                SubtitleText.Text =
                    "The following account(s) are already in an active Roblox session. " +
                    "You can skip them, launch them anyway, or cancel.";
            }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Action = ActiveSessionAction.Cancel;
            Close();
        }

        private void SkipActive_Click(object sender, RoutedEventArgs e)
        {
            Action = ActiveSessionAction.SkipActive;
            Close();
        }

        private void LaunchAnyway_Click(object sender, RoutedEventArgs e)
        {
            Action = ActiveSessionAction.LaunchAnyway;
            Close();
        }
    }
}
