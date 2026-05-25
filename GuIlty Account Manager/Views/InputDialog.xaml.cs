using System.Windows;
using System.Windows.Input;

namespace GuIltyAccountManager.Views
{
    public partial class InputDialog : Window
    {
        public string Value => InputBox.Text.Trim();

        public InputDialog(string title, string prompt)
        {
            InitializeComponent();
            TitleLabel.Text  = title;
            PromptLabel.Text = prompt;
        }

        private void Border_MouseDown(object sender, MouseButtonEventArgs e) => DragMove();
        private void OK_Click(object sender, RoutedEventArgs e)     => DialogResult = true;
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        { if (e.Key == Key.Enter) DialogResult = true; }
    }
}
