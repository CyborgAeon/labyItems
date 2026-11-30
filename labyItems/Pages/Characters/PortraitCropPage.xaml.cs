using Microsoft.Maui.Graphics;

namespace labyItems.Pages.Characters;

public partial class PortraitCropPage : ContentPage, IDrawable
{
    private readonly TaskCompletionSource<bool> _selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<bool, Task<(byte[] Preview, int Width, int Height)?>> _load;
    private readonly Func<Rect, Task> _save;
    private readonly Func<Task>? _restoreDefault;
    private double _imageWidth;
    private double _imageHeight;
    private double _diameter;
    private Point _offset;
    private Point _panStart;
    private double _zoom = 1;
    private bool _pinching;
    private bool _loading;
    private bool _closing;
    private bool _attached;

    public PortraitCropPage(
        Func<bool, Task<(byte[] Preview, int Width, int Height)?>> load,
        Func<Rect, Task> save,
        Func<Task>? restoreDefault)
    {
        _load = load;
        _save = save;
        _restoreDefault = restoreDefault;
        InitializeComponent();
        Camera.IsVisible = MediaPicker.Default.IsCaptureSupported;
        DefaultIcon.IsVisible = restoreDefault is not null;
        Guide.Drawable = this;
    }

    private async void OnChooseImageClicked(object? sender, EventArgs e) => await LoadAsync(capture: false);

    private async void OnTakePhotoClicked(object? sender, EventArgs e) => await LoadAsync(capture: true);

    private async void OnDefaultIconClicked(object? sender, EventArgs e) => await CloseAsync(_restoreDefault);

    private async Task LoadAsync(bool capture)
    {
        if (_loading || _closing)
            return;

        _loading = true;
        Sources.IsEnabled = false;
        Confirm.IsEnabled = false;
        try
        {
            if (await _load(capture) is not { } photo)
                return;

            _imageWidth = photo.Width;
            _imageHeight = photo.Height;
            _offset = default;
            Zoom.Value = 1;
            Photo.Source = ImageSource.FromStream(() => new MemoryStream(photo.Preview, writable: false));
            Instructions.IsVisible = Viewport.IsVisible = ZoomControls.IsVisible = Confirm.IsVisible = true;
            UpdatePreview();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Could not open portrait", ex.Message, "OK");
        }
        finally
        {
            _loading = false;
            Sources.IsEnabled = true;
            Confirm.IsEnabled = _diameter > 0;
        }
    }

    public Task<bool> Selection => _selection.Task;

    private double Scale => _diameter / Math.Min(_imageWidth, _imageHeight) * _zoom;

    private void OnViewportSizeChanged(object? sender, EventArgs e)
    {
        var diameter = Math.Max(0, Math.Min(Viewport.Width, Viewport.Height) - 32);
        if (_diameter > 0)
            _offset = new Point(_offset.X * diameter / _diameter, _offset.Y * diameter / _diameter);

        _diameter = diameter;
        Confirm.IsEnabled = diameter > 0 && !_loading && !_closing;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_imageWidth <= 0 || _imageHeight <= 0)
            return;

        var width = _imageWidth * Scale;
        var height = _imageHeight * Scale;
        var maxX = Math.Max(0, (width - _diameter) / 2);
        var maxY = Math.Max(0, (height - _diameter) / 2);
        _offset = new Point(Math.Clamp(_offset.X, -maxX, maxX), Math.Clamp(_offset.Y, -maxY, maxY));

        AbsoluteLayout.SetLayoutBounds(Photo, new Rect(
            (Viewport.Width - width) / 2 + _offset.X,
            (Viewport.Height - height) / 2 + _offset.Y,
            width, height));
        Guide.Invalidate();
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (e.StatusType == GestureStatus.Started)
            _panStart = _offset;
        else if (e.StatusType == GestureStatus.Running && !_pinching)
        {
            _offset = new Point(_panStart.X + e.TotalX, _panStart.Y + e.TotalY);
            UpdatePreview();
        }
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        _pinching = e.Status is GestureStatus.Started or GestureStatus.Running;
        if (e.Status == GestureStatus.Running)
            Zoom.Value = Math.Clamp(_zoom * e.Scale, Zoom.Minimum, Zoom.Maximum);
    }

    private void OnZoomChanged(object? sender, ValueChangedEventArgs e)
    {
        if (e.NewValue < 1)
            return;

        var ratio = e.NewValue / _zoom;
        _offset = new Point(_offset.X * ratio, _offset.Y * ratio);
        _zoom = e.NewValue;
        UpdatePreview();
    }

    private void OnResetClicked(object? sender, EventArgs e)
    {
        _offset = default;
        Zoom.Value = 1;
        UpdatePreview();
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var x = dirtyRect.Center.X;
        var y = dirtyRect.Center.Y;
        var radius = (float)_diameter / 2;
        var shade = new PathF();
        shade.AppendRectangle(dirtyRect);
        shade.AppendCircle(x, y, radius);
        canvas.FillColor = Colors.Black.WithAlpha(0.65f);
        canvas.FillPath(shade, WindingMode.EvenOdd);
        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 2;
        canvas.DrawCircle(x, y, radius);
    }

    private async void OnConfirmClicked(object? sender, EventArgs e)
    {
        if (_diameter <= 0)
            return;

        var side = _diameter / Scale;
        var crop = new Rect(
            (_imageWidth - side) / 2 - _offset.X / Scale,
            (_imageHeight - side) / 2 - _offset.Y / Scale,
            side, side);
        await CloseAsync(() => _save(crop));
    }

    private async void OnCancelClicked(object? sender, EventArgs e) => await CloseAsync(null);

    private async Task CloseAsync(Func<Task>? save)
    {
        if (_loading || _closing)
            return;

        _closing = true;
        Confirm.IsEnabled = false;
        try
        {
            if (save is not null)
                await save();

            await Navigation.PopAsync();
            _selection.TrySetResult(save is not null);
        }
        catch (Exception ex)
        {
            _closing = false;
            Confirm.IsEnabled = _diameter > 0;
            await DisplayAlert("Portrait update failed", ex.Message, "OK");
        }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync(null);
        return true;
    }

    protected override void OnParentSet()
    {
        base.OnParentSet();
        if (Parent is not null)
            _attached = true;
        else if (_attached && !_closing)
            _selection.TrySetResult(false);
    }
}
