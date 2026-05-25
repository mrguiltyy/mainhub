using System.Windows;

namespace GuIltyAccountManager.Views
{
    public partial class CreateRoomDialog : Window
    {
        public string RoomName  { get; private set; } = "";
        public bool   IsPublic  { get; private set; }
        public bool   IsPrivate { get; private set; }

        public CreateRoomDialog()
        {
            InitializeComponent();
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            string name = RoomNameBox.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                RoomNameBox.Focus();
                return;
            }
            RoomName  = name;
            IsPublic  = PublicCheck.IsChecked == true;
            IsPrivate = PrivateCheck.IsChecked == true;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
            => DialogResult = false;
    }
}
