using Microsoft.Maui.Graphics;

namespace labyItems.Controls;

/// <summary>
/// Gold fantasy divider that separates a section header from its content: a double gilt rule
/// fading out at both ends, with a gilded lozenge and scroll curls at its centre.
/// </summary>
public sealed class GildedDividerView : GraphicsView
{
    public GildedDividerView()
    {
        Drawable = new GildedDividerDrawable();
        HeightRequest = 24;
        InputTransparent = true;
    }

    private sealed class GildedDividerDrawable : IDrawable
    {
        private static Color GiltLight => global::labyItems.Theming.ThemePalette.Hex("#F3D98C");
        private static Color GiltMid => global::labyItems.Theming.ThemePalette.Hex("#C9A24A");
        private static Color GiltDark => global::labyItems.Theming.ThemePalette.Hex("#8A5E1C");

        public void Draw(ICanvas canvas, RectF rect)
        {
            if (rect.Width < 80)
                return;

            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            const float gap = 40f;
            var left = rect.Left + rect.Width * 0.03f;
            var right = rect.Right - rect.Width * 0.03f;

            Rule(canvas, left, cx - gap, cy - 2f, 1.6f, fadeLeft: true);
            Rule(canvas, left + 18f, cx - gap, cy + 2.5f, 0.8f, fadeLeft: true);
            Rule(canvas, cx + gap, right, cy - 2f, 1.6f, fadeLeft: false);
            Rule(canvas, cx + gap, right - 18f, cy + 2.5f, 0.8f, fadeLeft: false);

            canvas.StrokeColor = GiltDark;
            canvas.StrokeSize = 1.4f;
            canvas.StrokeLineCap = LineCap.Round;
            foreach (var dir in new[] { -1f, 1f })
            {
                var curl = new PathF();
                curl.MoveTo(cx + dir * 38f, cy);
                curl.CurveTo(cx + dir * 30f, cy - 9f, cx + dir * 20f, cy - 6f, cx + dir * 22f, cy);
                curl.CurveTo(cx + dir * 24f, cy + 5f, cx + dir * 30f, cy + 3f, cx + dir * 28f, cy - 1f);
                canvas.DrawPath(curl);
                canvas.FillColor = GiltMid;
                canvas.FillCircle(cx + dir * 46f, cy, 1.8f);
            }

            var lozenge = new PathF();
            lozenge.MoveTo(cx, cy - 9f);
            lozenge.LineTo(cx + 12f, cy);
            lozenge.LineTo(cx, cy + 9f);
            lozenge.LineTo(cx - 12f, cy);
            lozenge.Close();
            var box = new RectF(cx - 12f, cy - 9f, 24f, 18f);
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
            }, box);
            canvas.FillPath(lozenge);
            canvas.StrokeColor = GiltDark;
            canvas.StrokeSize = 1f;
            canvas.DrawPath(lozenge);
            canvas.FillColor = global::labyItems.Theming.ThemePalette.Hex("#FBF1D6");
            canvas.FillCircle(cx, cy, 2.2f);
        }

        private static void Rule(ICanvas canvas, float x1, float x2, float y, float thickness, bool fadeLeft)
        {
            var clear = GiltMid.WithAlpha(0f);
            var solid = GiltDark.WithAlpha(0.9f);
            var area = new RectF(x1, y - thickness / 2f, x2 - x1, thickness);
            canvas.SetFillPaint(new LinearGradientPaint
            {
                GradientStops = new[]
                {
                    new PaintGradientStop(0f, fadeLeft ? clear : solid),
                    new PaintGradientStop(0.6f, GiltMid),
                    new PaintGradientStop(1f, fadeLeft ? solid : clear)
                },
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            }, area);
            canvas.FillRectangle(area);
        }
    }
}
