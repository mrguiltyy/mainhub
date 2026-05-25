using System.Windows;
using System.Windows.Input;

namespace GuIltyAccountManager.Views
{
    public partial class AddAccountDialog : Window
    {
        public string Cookie { get; private set; } = "";

        public AddAccountDialog() => InitializeComponent();

        private void Header_MouseDown(object sender, MouseButtonEventArgs e) => DragMove();

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            string raw = CookieBox.Text.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                MessageBox.Show("Please paste your cookie.", "Required",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Cookie = Services.RobloxApiService.NormalizeCookie(raw);
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
