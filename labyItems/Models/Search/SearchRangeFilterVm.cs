using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace labyItems.Models.Search;

public sealed class SearchRangeFilterVm : INotifyPropertyChanged
{
    private int _minimum;
    private int _maximum;
    private readonly Action<SearchRange?>? _commit;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal SearchRangeFilterVm(string title, int limit, SearchRange selected, Action<SearchRange?>? commit = null)
    {
        Title = title;
        Limit = Math.Max(1, limit);
        _minimum = Math.Clamp(selected.Minimum, 0, Limit);
        _maximum = Math.Clamp(selected.Maximum, _minimum, Limit);
        _commit = commit;
    }

    public string Title { get; }
    public int Limit { get; }

    public int Minimum
    {
        get => _minimum;
        set
        {
            SetEndpoint(ref _minimum, Math.Clamp(value, 0, Maximum));
        }
    }

    public int Maximum
    {
        get => _maximum;
        set
        {
            SetEndpoint(ref _maximum, Math.Clamp(value, Minimum, Limit));
        }
    }

    private void SetEndpoint(ref int endpoint, int value, [CallerMemberName] string? property = null)
    {
        if (endpoint == value)
            return;

        endpoint = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        _commit?.Invoke(Minimum == 0 && Maximum == Limit ? null : new SearchRange(Minimum, Maximum));
    }
}
