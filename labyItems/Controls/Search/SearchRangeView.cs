using labyItems.Models.Search;

namespace labyItems.Controls;

public sealed class SearchRangeView : VerticalStackLayout
{
    private const float Inset = 15;
    private readonly GraphicsView _track;
    private readonly RangeDrawable _drawable;
    private SearchRangeFilterVm? _range;
    private bool _moveMinimum;

    public SearchRangeView()
    {
        Spacing = 0;
        _drawable = new RangeDrawable
        {
            Accent = (Color)Application.Current!.Resources["AccentMaroonColor"],
            Muted = (Color)Application.Current.Resources["MutedTextColor"]
        };
        _track = new GraphicsView { Drawable = _drawable, HeightRequest = 44 };
        _track.StartInteraction += (_, args) =>
        {
            if (_range == null || args.Touches.Length == 0)
                return;

            var value = GetValue(args.Touches[0].X);
            if (_range.Minimum == _range.Maximum && value == _range.Minimum)
            {
                _moveMinimum = !_moveMinimum;
                return;
            }
            _moveMinimum = Math.Abs(value - _range.Minimum) <= Math.Abs(value - _range.Maximum);
            MoveThumb(value);
        };
        _track.DragInteraction += (_, args) =>
        {
            if (_range != null && args.Touches.Length > 0)
                MoveThumb(GetValue(args.Touches[0].X));
        };
        Children.Add(_track);

        var values = new Grid { ColumnDefinitions = new(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)), ColumnSpacing = 8 };
        values.Add(CreateEndpoint("Minimum", nameof(SearchRangeFilterVm.Minimum)), 0, 0);
        values.Add(CreateEndpoint("Maximum", nameof(SearchRangeFilterVm.Maximum)), 1, 0);
        Children.Add(values);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_range != null)
            _range.PropertyChanged -= OnRangeChanged;
        _range = BindingContext as SearchRangeFilterVm;
        if (_range != null)
            _range.PropertyChanged += OnRangeChanged;
        if (_track != null)
        {
            _drawable.Range = _range;
            _track.Invalidate();
        }
    }

    private void OnRangeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        => _track.Invalidate();

    private int GetValue(float x)
        => (int)Math.Round(Math.Clamp((x - Inset) / Math.Max(1, _track.Width - 2 * Inset), 0, 1) * _range!.Limit);

    private void MoveThumb(int value)
    {
        if (_moveMinimum)
            _range!.Minimum = value;
        else
            _range!.Maximum = value;
    }

    private static View CreateEndpoint(string label, string property)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Add(new Label { Text = label, FontSize = 12 });
        var entry = new Entry { Keyboard = Keyboard.Numeric, MinimumHeightRequest = 44 };
        SemanticProperties.SetDescription(entry, label);
        entry.SetBinding(Entry.TextProperty, property, BindingMode.OneWay);
        entry.TextChanged += (_, _) =>
        {
            if (!entry.IsFocused || entry.BindingContext is not SearchRangeFilterVm range
                || !int.TryParse(entry.Text, out var value))
                return;

            if (property == nameof(SearchRangeFilterVm.Minimum) && value >= 0 && value <= range.Maximum)
                range.Minimum = value;
            else if (property == nameof(SearchRangeFilterVm.Maximum) && value >= range.Minimum && value <= range.Limit)
                range.Maximum = value;
        };
        entry.Unfocused += (_, _) => entry.SetBinding(Entry.TextProperty, property, BindingMode.OneWay);
        stack.Add(entry);
        return stack;
    }

    private sealed class RangeDrawable : IDrawable
    {
        public SearchRangeFilterVm? Range { get; set; }
        public Color Accent { get; init; } = Colors.Black;
        public Color Muted { get; init; } = Colors.Gray;

        public void Draw(ICanvas canvas, RectF rect)
        {
            if (Range is not { } range)
                return;

            var width = Math.Max(1, rect.Width - 2 * Inset);
            var y = rect.Center.Y;
            var min = Inset + width * range.Minimum / range.Limit;
            var max = Inset + width * range.Maximum / range.Limit;
            canvas.StrokeSize = 3;
            canvas.StrokeColor = Muted;
            canvas.DrawLine(Inset, y, Inset + width, y);
            canvas.StrokeColor = Accent;
            canvas.DrawLine(min, y, max, y);
            canvas.FillColor = Accent;
            canvas.FillCircle(min, y, 9);
            canvas.FillCircle(max, y, 9);
        }
    }
}
