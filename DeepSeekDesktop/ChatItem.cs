using System.ComponentModel;

namespace DeepSeekDesktop;

public sealed class ChatItem : INotifyPropertyChanged
{
    private bool _selected;

    public string url { get; set; } = string.Empty;

    public string title { get; set; } = string.Empty;

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
            {
                return;
            }

            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
