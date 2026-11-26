using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GBadge.Windows.Views;

/// <summary>One row of the slot list: number, thumbnail and a one-line summary.</summary>
public sealed class SlotItem(int index) : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;
    private string _title = "";
    private string _subtitle = "";
    private double _opacity = 1;
    private Visibility _playing = Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; } = index;

    public string Number => (Index + 1).ToString();

    public ImageSource? Thumbnail { get => _thumbnail; set => Set(ref _thumbnail, value); }

    public string Title { get => _title; set => Set(ref _title, value); }

    public string Subtitle { get => _subtitle; set => Set(ref _subtitle, value); }

    /// <summary>Empty slots are drawn faded: the badge skips them.</summary>
    public double Opacity { get => _opacity; set => Set(ref _opacity, value); }

    public Visibility PlayingVisibility { get => _playing; set => Set(ref _playing, value); }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
