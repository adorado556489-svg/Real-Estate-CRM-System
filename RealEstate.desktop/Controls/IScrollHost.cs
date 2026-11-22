namespace RealEstate.desktop.Controls;

/// <summary>
/// Implemented by page containers that scroll their own content, so child controls
/// that swallow the mouse wheel (such as the property table) can forward it.
/// </summary>
public interface IScrollHost
{
    /// <summary>Scrolls by a mouse-wheel delta (120 = one notch; positive scrolls up).</summary>
    void ScrollByWheel(int wheelDelta);
}
