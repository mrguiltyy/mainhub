using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class ChatWindow : Window
    {
        private readonly ObservableCollection<ChatMessage> _messages = new();
        private ChatRoom? _currentRoom;
        private DispatcherTimer? _pollTimer;
        private DateTime _lastMessageTime = DateTime.MinValue;
        private bool _isVip => SupabaseAuthService.Plan == "vip";

        public ChatWindow()
        {
            InitializeComponent();
            MessagesList.ItemsSource = _messages;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            PlanBadge.Text = _isVip ? "VIP" : "FREE";
            CreateRoomBtn.IsEnabled = _isVip;
            CreateRoomBtn.ToolTip   = _isVip
                ? "Create a new room"
                : "VIP required to create rooms — upgrade at guiltyhub.lol/store";
            await LoadRoomsAsync();
        }

        // ── Title bar ──────────────────────────────────────────────────────────
        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            StopPolling();
            Close();
        }

        // ── Rooms ──────────────────────────────────────────────────────────────
        private async Task LoadRoomsAsync()
        {
            var myTask  = ChatService.GetMyRoomsAsync();
            var pubTask = ChatService.GetPublicRoomsAsync();
            await Task.WhenAll(myTask, pubTask);

            MyRoomsList.ItemsSource     = myTask.Result;
            PublicRoomsList.ItemsSource = pubTask.Result;
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
            => await LoadRoomsAsync();

        private async void RoomList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count == 0) return;
            var room = (ChatRoom)e.AddedItems[0]!;

            // Deselect the other list
            if (sender == MyRoomsList)     PublicRoomsList.SelectedItem = null;
            else                           MyRoomsList.SelectedItem     = null;

            await OpenRoomAsync(room);
        }

        private async Task OpenRoomAsync(ChatRoom room)
        {
            StopPolling();
            _currentRoom = room;
            _messages.Clear();
            _lastMessageTime = DateTime.MinValue;

            // Show UI
            EmptyState.Visibility     = Visibility.Collapsed;
            EmptyHeaderText.Visibility = Visibility.Collapsed;
            RoomHeader.Visibility     = Visibility.Visible;
            MessagesScroll.Visibility = Visibility.Visible;
            InputBar.Visibility       = Visibility.Visible;

            RoomNameText.Text = room.Name;
            PrivateBadge.Visibility = room.InviteOnly ? Visibility.Visible : Visibility.Collapsed;
            DeleteRoomBtn.Visibility = room.IsOwner ? Visibility.Visible : Visibility.Collapsed;
            InviteBtn.Visibility = (room.IsOwner && room.InviteOnly) ? Visibility.Visible : Visibility.Collapsed;

            int members = await ChatService.GetMemberCountAsync(room.Id);
            RoomMembersText.Text = $"{members} member{(members == 1 ? "" : "s")}";

            var msgs = await ChatService.GetMessagesAsync(room.Id, 60);
            foreach (var m in msgs) _messages.Add(m);
            if (msgs.Any()) _lastMessageTime = msgs.Last().CreatedAt;

            ScrollToBottom();
            StartPolling();
        }

        // ── Create room ────────────────────────────────────────────────────────
        private async void CreateRoom_Click(object sender, RoutedEventArgs e)
        {
            if (!_isVip)
            {
                MessageBox.Show(
                    "Creating rooms requires a VIP subscription.\n\nUpgrade at guiltyhub.lol/store.",
                    "VIP Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new CreateRoomDialog();
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            var (room, err) = await ChatService.CreateRoomAsync(
                dlg.RoomName, dlg.IsPublic, dlg.IsPrivate);

            if (err != null)
            {
                MessageBox.Show(err, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await LoadRoomsAsync();
            if (room != null) await OpenRoomAsync(room);
        }

        // ── Join room ──────────────────────────────────────────────────────────
        private async void JoinRoom_Click(object sender, RoutedEventArgs e)
            => await TryJoinAsync();

        private async void JoinCodeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) await TryJoinAsync();
        }

        private async Task TryJoinAsync()
        {
            string code = JoinCodeBox.Text.Trim().ToUpper();
            if (code.Length < 6) return;

            var (room, err) = await ChatService.JoinRoomByCodeAsync(code);
            if (err != null)
            {
                MessageBox.Show(err, "Cannot Join", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            JoinCodeBox.Clear();
            await LoadRoomsAsync();
            if (room != null) await OpenRoomAsync(room);
        }

        // ── Delete room ────────────────────────────────────────────────────────
        private async void DeleteRoom_Click(object sender, RoutedEventArgs e)
        {
            if (_currentRoom == null) return;
            if (MessageBox.Show(
                    $"Delete \"{_currentRoom.Name}\"?\nAll messages will be permanently lost.",
                    "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning)
                != MessageBoxResult.Yes) return;

            await ChatService.DeleteRoomAsync(_currentRoom.Id);
            StopPolling();
            _currentRoom = null;
            _messages.Clear();
            EmptyState.Visibility      = Visibility.Visible;
            EmptyHeaderText.Visibility = Visibility.Visible;
            RoomHeader.Visibility      = Visibility.Collapsed;
            MessagesScroll.Visibility  = Visibility.Collapsed;
            InputBar.Visibility        = Visibility.Collapsed;
            await LoadRoomsAsync();
        }

        // ── Invite ─────────────────────────────────────────────────────────────
        private async void Invite_Click(object sender, RoutedEventArgs e)
        {
            if (_currentRoom == null) return;

            var dlg = new InputDialog(
                "Invite User",
                "Enter the username or display name of the person to invite:");
            dlg.Owner = this;
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value)) return;

            string username = dlg.Value.Trim();
            var result = await ChatService.InviteByUsernameAsync(_currentRoom.Id, username);
            if (result.Error != null)
                MessageBox.Show(result.Error, "Invite Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show($"\"{username}\" has been invited to {_currentRoom.Name}!",
                    "Invited", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ── Messaging ──────────────────────────────────────────────────────────
        private async void Send_Click(object sender, RoutedEventArgs e)
            => await TrySendAsync();

        private async void MessageInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !Keyboard.IsKeyDown(Key.LeftShift))
            {
                e.Handled = true;
                await TrySendAsync();
            }
        }

        private void MessageInput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            CharCount.Text = $"{MessageInput.Text.Length}/500";
            SendStatus.Visibility = Visibility.Collapsed;
        }

        private async Task TrySendAsync()
        {
            if (_currentRoom == null) return;
            string content = MessageInput.Text.Trim();
            if (string.IsNullOrEmpty(content)) return;

            MessageInput.IsEnabled = false;
            var (ok, err) = await ChatService.SendMessageAsync(_currentRoom.Id, content);
            MessageInput.IsEnabled = true;

            if (!ok)
            {
                SendStatus.Text       = err ?? "Failed to send.";
                SendStatus.Visibility = Visibility.Visible;
                MessageInput.Focus();
                return;
            }

            MessageInput.Clear();
            MessageInput.Focus();
        }

        // ── Polling ────────────────────────────────────────────────────────────
        private void StartPolling()
        {
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _pollTimer.Tick += PollTick;
            _pollTimer.Start();
        }

        private void StopPolling()
        {
            _pollTimer?.Stop();
            _pollTimer = null;
        }

        private async void PollTick(object? sender, EventArgs e)
        {
            if (_currentRoom == null) return;
            try
            {
                var since = _lastMessageTime == DateTime.MinValue
                    ? DateTime.UtcNow.AddMinutes(-5)
                    : _lastMessageTime;

                var newMsgs = await ChatService.GetMessagesSinceAsync(_currentRoom.Id, since);
                if (newMsgs.Count == 0) return;

                foreach (var m in newMsgs)
                {
                    if (_messages.Any(x => x.Id == m.Id)) continue;
                    _messages.Add(m);
                }
                _lastMessageTime = newMsgs.Last().CreatedAt;
                ScrollToBottom();
            }
            catch { }
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        private void ScrollToBottom()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                MessagesScroll.ScrollToEnd();
            }));
        }

        protected override void OnClosed(EventArgs e)
        {
            StopPolling();
            base.OnClosed(e);
        }
    }
}
