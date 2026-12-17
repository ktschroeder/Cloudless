using System.Windows;

namespace Cloudless;

internal sealed class GalleryVerticalDragGesture
{
    private readonly double _minimumVerticalDragDistance;
    private Point _startPosition;
    private double _startOffset;
    private bool _isTracking;

    public bool IsDragging { get; private set; }

    public GalleryVerticalDragGesture(double minimumVerticalDragDistance)
    {
        _minimumVerticalDragDistance = minimumVerticalDragDistance;
    }

    public void Begin(Point startPosition, double startOffset)
    {
        _startPosition = startPosition;
        _startOffset = startOffset;
        _isTracking = true;
        IsDragging = false;
    }

    public bool TryUpdate(Point position, bool leftButtonPressed, out double targetOffset)
    {
        targetOffset = _startOffset;
        if (!_isTracking || !leftButtonPressed)
            return false;

        double horizontalDelta = position.X - _startPosition.X;
        double verticalDelta = position.Y - _startPosition.Y;
        if (!IsDragging &&
            Math.Abs(verticalDelta) >= _minimumVerticalDragDistance)
        {
            IsDragging = true;
        }

        if (!IsDragging)
            return false;

        targetOffset = _startOffset - verticalDelta;
        return true;
    }

    public bool Complete()
    {
        bool wasDragging = IsDragging;
        _isTracking = false;
        IsDragging = false;
        return wasDragging;
    }
}
