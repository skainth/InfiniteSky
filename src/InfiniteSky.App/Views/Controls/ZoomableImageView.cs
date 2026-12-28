namespace InfiniteSky.App.Views.Controls;

public sealed class ZoomChangedEventArgs : EventArgs
{
    public double Scale { get; }
    public bool IsZoomedOrPinching { get; }

    public ZoomChangedEventArgs(double scale, bool isZoomedOrPinching)
    {
        Scale = scale;
        IsZoomedOrPinching = isZoomedOrPinching;
    }
}

public class ZoomableImageView : ContentView
{
    private const double MinScale = 1.0;
    private const double MaxScale = 5.0;
    private const double DoubleTapScale = 2.5;
    private const double ZoomActiveThreshold = 1.01;
    private const double SnapResetThreshold = 1.03;
    private const double DoubleTapResetThreshold = 1.05;
    private const uint ZoomAnimationMs = 180;

    private readonly Grid _containerGrid;
    private readonly Image _image;
    private readonly PinchGestureRecognizer _pinchGesture;
    private readonly TapGestureRecognizer _doubleTapGesture;
    private readonly PanGestureRecognizer _panGesture;

    private double _currentScale = MinScale;
    private double _xOffset;
    private double _yOffset;
    private double _panStartX;
    private double _panStartY;
    private bool _isPinching;
    private bool _isPanAttached;

    public static readonly BindableProperty SourceProperty =
        BindableProperty.Create(
            nameof(Source),
            typeof(ImageSource),
            typeof(ZoomableImageView),
            defaultValue: null,
            propertyChanged: OnSourceChanged);

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public event EventHandler<ZoomChangedEventArgs>? ZoomChanged;

    public ZoomableImageView()
    {
        _image = new Image
        {
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            AnchorX = 0.5,
            AnchorY = 0.5
        };

        _containerGrid = new Grid
        {
            IsClippedToBounds = true,
            BackgroundColor = Colors.Transparent,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children = { _image }
        };

        _pinchGesture = new PinchGestureRecognizer();
        _pinchGesture.PinchUpdated += OnPinchUpdated;

        _doubleTapGesture = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        _doubleTapGesture.Tapped += OnDoubleTapped;

        _panGesture = new PanGestureRecognizer();
        _panGesture.PanUpdated += OnPanUpdated;

        // Attach recognizers to the unscaled container so pan coordinates never jitter
        // and ScaleOrigin always stays in unscaled container coordinates.
        _containerGrid.GestureRecognizers.Add(_pinchGesture);
        _containerGrid.GestureRecognizers.Add(_doubleTapGesture);
        _containerGrid.SizeChanged += OnContainerSizeChanged;

        Content = _containerGrid;
    }

    public void ResetZoom(bool animated = true)
    {
        _isPinching = false;
        _currentScale = MinScale;
        _xOffset = 0;
        _yOffset = 0;

        SyncPanGestureAttachment();
        SetParentDisallowIntercept(false);
        RaiseZoomChanged();

        _image.CancelAnimations();
        if (animated)
        {
            _ = Task.WhenAll(
                _image.ScaleToAsync(MinScale, ZoomAnimationMs, Easing.CubicOut),
                _image.TranslateToAsync(0, 0, ZoomAnimationMs, Easing.CubicOut));
        }
        else
        {
            _image.Scale = MinScale;
            _image.TranslationX = 0;
            _image.TranslationY = 0;
        }
    }

    private static void OnSourceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not ZoomableImageView view)
            return;

        // Reset transform immediately so recycled CarouselView cells never inherit stale zoom state.
        view.ResetZoom(animated: false);
        view._image.Source = newValue as ImageSource;
    }

    private void OnContainerSizeChanged(object? sender, EventArgs e)
    {
        if (_currentScale <= ZoomActiveThreshold)
            return;

        var width = _containerGrid.Width;
        var height = _containerGrid.Height;
        if (width <= 0 || height <= 0)
            return;

        ClampTranslation(ref _xOffset, ref _yOffset, _currentScale, width, height);
        _image.TranslationX = _xOffset;
        _image.TranslationY = _yOffset;
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                _isPinching = true;
                _image.CancelAnimations();
                SetParentDisallowIntercept(true);
                RaiseZoomChanged();
                break;

            case GestureStatus.Running:
                if (double.IsNaN(e.Scale) || double.IsInfinity(e.Scale) || e.Scale <= 0)
                    return;

                var oldScale = _currentScale;
                var targetScale = Math.Clamp(oldScale * e.Scale, MinScale, MaxScale);

                var width = _containerGrid.Width;
                var height = _containerGrid.Height;
                if (width > 0 && height > 0 && oldScale > 0)
                {
                    var fx = (Math.Clamp(e.ScaleOrigin.X, 0, 1) - 0.5) * width;
                    var fy = (Math.Clamp(e.ScaleOrigin.Y, 0, 1) - 0.5) * height;
                    var ratio = targetScale / oldScale;
                    _xOffset = fx - (fx - _xOffset) * ratio;
                    _yOffset = fy - (fy - _yOffset) * ratio;
                    ClampTranslation(ref _xOffset, ref _yOffset, targetScale, width, height);
                }

                _currentScale = targetScale;
                _image.Scale = _currentScale;
                _image.TranslationX = _xOffset;
                _image.TranslationY = _yOffset;

                SyncPanGestureAttachment();
                RaiseZoomChanged();
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _isPinching = false;
                if (_currentScale <= SnapResetThreshold)
                {
                    ResetZoom(animated: true);
                }
                else
                {
                    if (_containerGrid.Width > 0 && _containerGrid.Height > 0)
                    {
                        ClampTranslation(ref _xOffset, ref _yOffset, _currentScale, _containerGrid.Width, _containerGrid.Height);
                        _image.TranslationX = _xOffset;
                        _image.TranslationY = _yOffset;
                    }

                    SyncPanGestureAttachment();
                    SetParentDisallowIntercept(true);
                    RaiseZoomChanged();
                }
                break;
        }
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (_isPinching || _currentScale <= ZoomActiveThreshold)
            return;

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _image.CancelAnimations();
                _panStartX = _xOffset;
                _panStartY = _yOffset;
                SetParentDisallowIntercept(true);
                break;

            case GestureStatus.Running:
                var width = _containerGrid.Width;
                var height = _containerGrid.Height;
                if (width <= 0 || height <= 0)
                    return;

                var nextX = _panStartX + e.TotalX;
                var nextY = _panStartY + e.TotalY;
                ClampTranslation(ref nextX, ref nextY, _currentScale, width, height);

                _xOffset = nextX;
                _yOffset = nextY;
                _image.TranslationX = _xOffset;
                _image.TranslationY = _yOffset;
                break;
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_isPinching)
            return;

        if (_currentScale > DoubleTapResetThreshold)
        {
            ResetZoom(animated: true);
            return;
        }

        var width = _containerGrid.Width;
        var height = _containerGrid.Height;
        double targetX = 0;
        double targetY = 0;

        if (width > 0 && height > 0)
        {
            var pos = e.GetPosition(_containerGrid);
            if (pos.HasValue)
            {
                var fx = pos.Value.X - width / 2.0;
                var fy = pos.Value.Y - height / 2.0;
                targetX = -fx * (DoubleTapScale - 1.0);
                targetY = -fy * (DoubleTapScale - 1.0);
            }

            ClampTranslation(ref targetX, ref targetY, DoubleTapScale, width, height);
        }

        _currentScale = DoubleTapScale;
        _xOffset = targetX;
        _yOffset = targetY;

        SyncPanGestureAttachment();
        SetParentDisallowIntercept(true);
        RaiseZoomChanged();

        _image.CancelAnimations();
        _ = Task.WhenAll(
            _image.ScaleToAsync(DoubleTapScale, ZoomAnimationMs, Easing.CubicOut),
            _image.TranslateToAsync(targetX, targetY, ZoomAnimationMs, Easing.CubicOut));
    }

    private void SyncPanGestureAttachment()
    {
        var shouldAttach = _currentScale > ZoomActiveThreshold;
        if (shouldAttach && !_isPanAttached)
        {
            _containerGrid.GestureRecognizers.Add(_panGesture);
            _isPanAttached = true;
        }
        else if (!shouldAttach && _isPanAttached)
        {
            _containerGrid.GestureRecognizers.Remove(_panGesture);
            _isPanAttached = false;
        }
    }

    private static void ClampTranslation(ref double x, ref double y, double scale, double width, double height)
    {
        var maxX = Math.Max(0, (width * (scale - 1.0)) / 2.0);
        var maxY = Math.Max(0, (height * (scale - 1.0)) / 2.0);
        x = Math.Clamp(x, -maxX, maxX);
        y = Math.Clamp(y, -maxY, maxY);
    }

    private void RaiseZoomChanged()
    {
        var isZoomedOrPinching = _isPinching || _currentScale > ZoomActiveThreshold;
        ZoomChanged?.Invoke(this, new ZoomChangedEventArgs(_currentScale, isZoomedOrPinching));
    }

    private void SetParentDisallowIntercept(bool disallow)
    {
#if ANDROID
        if (Handler?.PlatformView is Android.Views.View selfView)
            selfView.Parent?.RequestDisallowInterceptTouchEvent(disallow);
        if (_containerGrid.Handler?.PlatformView is Android.Views.View gridView)
            gridView.Parent?.RequestDisallowInterceptTouchEvent(disallow);
#endif
    }
}
