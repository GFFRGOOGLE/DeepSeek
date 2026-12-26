using System.ComponentModel;
using System.Windows;

namespace DeepSeekDesktop;

public partial class ChatSelectionWindow : Window
{
    private readonly List<ChatItem> _items;
    private bool _updating;

    public ChatSelectionWindow(IEnumerable<ChatItem> items)
    {
        InitializeComponent();
        _items = items.ToList();

        foreach (var item in _items)
        {
            item.Selected = false;
            item.PropertyChanged += Item_PropertyChanged;
        }

        ChatsList.ItemsSource = _items;
    }

    public List<ChatItem> SelectedChats { get; private set; } = new();

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_updating || e.PropertyName != nameof(ChatItem.Selected))
        {
            return;
        }

        _updating = true;
        SelectAllCheck.IsChecked = _items.Count > 0 && _items.All(item => item.Selected);
        _updating = false;
    }

    private void SelectAllCheck_Checked(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        foreach (var item in _items)
        {
            item.Selected = true;
        }

        SelectAllCheck.IsChecked = true;
        _updating = false;
    }

    private void SelectAllCheck_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        foreach (var item in _items)
        {
            item.Selected = false;
        }

        SelectAllCheck.IsChecked = false;
        _updating = false;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        SelectedChats = _items.Where(item => item.Selected).ToList();
        if (SelectedChats.Count == 0)
        {
            MessageBox.Show(this, "Выберите хотя бы один чат.",
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
