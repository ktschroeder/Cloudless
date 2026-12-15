using System.Windows;

namespace Cloudless;

internal sealed class FilmStripHorizontalDragGesture
{
    private readonly double _minimumHorizontalDragDistance;
    private Point _startPosition;
    private double _startOffset;
    private bool _isTracking;

    public bool IsDragging { get; private set; }

    public FilmStripHorizontalDragGesture(double minimumHorizontalDragDistance)
    {
        _minimumHorizontalDragDistance = minimumHorizontalDragDistance;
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
            Math.Abs(horizontalDelta) >= _minimumHorizontalDragDistance &&
            Math.Abs(horizontalDelta) > Math.Abs(verticalDelta))
        {
            IsDragging = true;
        }

        if (!IsDragging)
            return false;

        targetOffset = _startOffset - horizontalDelta;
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
