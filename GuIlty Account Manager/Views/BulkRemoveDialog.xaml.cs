using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using GuIltyAccountManager.Models;

namespace GuIltyAccountManager.Views
{
    public class RemovableAccountViewModel
    {
        public RobloxAccount Account { get; }
        public string DisplayName => string.IsNullOrEmpty(Account.Alias) ? Account.Username : Account.Alias;
        public string AvatarUrl   => Account.AvatarUrl;
        public string Group       => Account.Group;
        public bool IsChecked     { get; set; }
        public RemovableAccountViewModel(RobloxAccount a) => Account = a;
    }

    public partial class BulkRemoveDialog : Window
    {
        private readonly ObservableCollection<RemovableAccountViewModel> _items = new();
        public List<RobloxAccount> AccountsToRemove { get; } = new();

        public BulkRemoveDialog(IEnumerable<RobloxAccount> accounts)
        {
            InitializeComponent();
            foreach (var a in accounts)
                _items.Add(new RemovableAccountViewModel(a));
            AccountList.ItemsSource = _items;
            UpdateCount();
        }

        private void UpdateCount()
        {
            int checked_ = _items.Count(x => x.IsChecked);
            CountText.Text  = $"{checked_} of {_items.Count} selected";
            RemoveBtn.IsEnabled = checked_ > 0;
        }

        private void Check_Changed(object sender, RoutedEventArgs e) => UpdateCount();

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = true;
            AccountList.Items.Refresh();
            UpdateCount();
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = false;
            AccountList.Items.Refresh();
            UpdateCount();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            AccountsToRemove.AddRange(_items.Where(x => x.IsChecked).Select(x => x.Account));
            DialogResult = true;
            Close();
        }
    }
}
