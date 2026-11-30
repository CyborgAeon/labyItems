using Microsoft.Maui.Graphics;

namespace labyItems.Controls;

/// <summary>
/// Heraldic ribbon tag: a swallowtail banner with a gilt edge, filled with a bracket or race-family colour.
/// </summary>
public sealed class RibbonTagView : ContentView
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text), typeof(string), typeof(RibbonTagView), string.Empty);

    public static readonly BindableProperty FillColorProperty = BindableProperty.Create(
        nameof(FillColor), typeof(Color), typeof(RibbonTagView), Color.FromArgb("#530000"),
        propertyChanged: OnFillColorChanged);

    private readonly RibbonDrawable _drawable = new();
    private readonly GraphicsView _graphics;

    public RibbonTagView()
    {
        _graphics = new GraphicsView { Drawable = _drawable, InputTransparent = true };

        var label = new Label
        {
            FontFamily = "WolfsBane",
            FontSize = 12,
            TextColor = Color.FromArgb("#FBF1D6"),
            Padding = new Thickness(16, 5, 16, 4),
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.NoWrap,
            MaxLines = 1,
            InputTransparent = true
        };
        label.SetBinding(Label.TextProperty, new Binding(nameof(Text), source: this));

        var grid = new Grid();
        grid.Add(_graphics);
        grid.Add(label);
        Content = grid;

        HorizontalOptions = LayoutOptions.End;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
        _drawable.Fill = FillColor;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Color FillColor
    {
        get => (Color)GetValue(FillColorProperty);
        set => SetValue(FillColorProperty, value);
    }

    private static void OnFillColorChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not RibbonTagView view)
            return;

        view._drawable.Fill = newValue as Color ?? Color.FromArgb("#530000");
        view._graphics.Invalidate();
    }

    private sealed class RibbonDrawable : IDrawable
    {
        private static readonly Color GiltLight = Color.FromArgb("#F3D98C");
        private static readonly Color GiltMid = Color.FromArgb("#B8862E");
        private static readonly Color GiltDark = Color.FromArgb("#8A5E1C");

        public Color Fill { get; set; } = Color.FromArgb("#530000");

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (dirtyRect.Width < 20 || dirtyRect.Height < 8)
                return;

            var outer = Ribbon(dirtyRect, 7f);
            canvas.SetFillPaint(new LinearGradientPaint
            {
                GradientStops = new[]
                {
                    new PaintGradientStop(0f, GiltLight),
                    new PaintGradientStop(0.55f, GiltMid),
                    new PaintGradientStop(1f, GiltDark)
                },
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            }, dirtyRect);
            canvas.FillPath(outer);

            var innerRect = new RectF(dirtyRect.X + 1.5f, dirtyRect.Y + 1.5f, dirtyRect.Width - 3f, dirtyRect.Height - 3f);
            var inner = Ribbon(innerRect, 6f);
            canvas.FillColor = Fill;
            canvas.FillPath(inner);

            canvas.SetFillPaint(new LinearGradientPaint
            {
                GradientStops = new[]
                {
                    new PaintGradientStop(0f, Colors.White.WithAlpha(0.18f)),
                    new PaintGradientStop(0.45f, Colors.White.WithAlpha(0f)),
                    new PaintGradientStop(1f, Colors.Black.WithAlpha(0.18f))
                },
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            }, innerRect);
            canvas.FillPath(inner);

            canvas.StrokeColor = GiltLight.WithAlpha(0.4f);
            canvas.StrokeSize = 1f;
            canvas.DrawLine(dirtyRect.Left + 9f, dirtyRect.Top + 4f, dirtyRect.Right - 9f, dirtyRect.Top + 4f);
            canvas.DrawLine(dirtyRect.Left + 9f, dirtyRect.Bottom - 4f, dirtyRect.Right - 9f, dirtyRect.Bottom - 4f);
        }

        private static PathF Ribbon(RectF r, float notch)
        {
            var path = new PathF();
            path.MoveTo(r.Left, r.Top);
            path.LineTo(r.Right, r.Top);
            path.LineTo(r.Right - notch, r.Center.Y);
            path.LineTo(r.Right, r.Bottom);
            path.LineTo(r.Left, r.Bottom);
            path.LineTo(r.Left + notch, r.Center.Y);
            path.Close();
            return path;
        }
    }
}
