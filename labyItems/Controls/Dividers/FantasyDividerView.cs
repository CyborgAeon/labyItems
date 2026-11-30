using Microsoft.Maui.Graphics;

namespace labyItems.Controls;

/// <summary>
/// Subtle gilt rule drawn between parchment rows: a hairline that fades out at both ends,
/// broken in the middle by a small lozenge fleuron with a dot either side.
/// </summary>
public sealed class FantasyDividerView : GraphicsView
{
    public FantasyDividerView()
    {
        Drawable = new DividerDrawable();
        HeightRequest = 14;
        InputTransparent = true;
    }

    private sealed class DividerDrawable : IDrawable
    {
        private static Color Gilt => global::labyItems.Theming.ThemePalette.Hex("#C9A24A");
        private static Color Ink => global::labyItems.Theming.ThemePalette.Hex("#8A6A3A");

        public void Draw(ICanvas canvas, RectF rect)
        {
            if (rect.Width < 60)
                return;

            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            const float gap = 22f;

            DrawRule(canvas, rect.Left + rect.Width * 0.06f, cx - gap, cy, fadeLeft: true);
            DrawRule(canvas, cx + gap, rect.Right - rect.Width * 0.06f, cy, fadeLeft: false);

            var lozenge = new PathF();
            lozenge.MoveTo(cx, cy - 5f);
            lozenge.LineTo(cx + 7f, cy);
            lozenge.LineTo(cx, cy + 5f);
            lozenge.LineTo(cx - 7f, cy);
            lozenge.Close();
            canvas.FillColor = Gilt.WithAlpha(0.35f);
            canvas.FillPath(lozenge);
            canvas.StrokeColor = Ink.WithAlpha(0.55f);
            canvas.StrokeSize = 1f;
            canvas.DrawPath(lozenge);

            canvas.FillColor = Ink.WithAlpha(0.6f);
            canvas.FillCircle(cx, cy, 1.4f);
            canvas.FillCircle(cx - 14f, cy, 1.3f);
            canvas.FillCircle(cx + 14f, cy, 1.3f);
        }

        private static void DrawRule(ICanvas canvas, float x1, float x2, float y, bool fadeLeft)
        {
            var clear = Gilt.WithAlpha(0f);
            var solid = Ink.WithAlpha(0.5f);
            canvas.SetFillPaint(new LinearGradientPaint
            {
                GradientStops = new[]
                {
                    new PaintGradientStop(0f, fadeLeft ? clear : solid),
                    new PaintGradientStop(1f, fadeLeft ? solid : clear)
                },
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            }, new RectF(x1, y - 0.5f, x2 - x1, 1f));
            canvas.FillRectangle(x1, y - 0.5f, x2 - x1, 1f);
        }
    }
}
