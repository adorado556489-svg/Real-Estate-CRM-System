using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Thin, theme-coloured vertical scrollbar (custom painted). The thumb widens slightly on hover
/// and while dragging; clicking the track pages up or down.
/// </summary>
public sealed class ThinScrollBar : Control
{
    private int _contentSize;
    private int _viewportSize;
    private int _value;
    private bool _hover;
    private bool _dragging;
    private int _dragOffset;

    public ThinScrollBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.Canvas;
        AccessibleRole = AccessibleRole.ScrollBar;
        AccessibleName = "Page scroll";
    }

    /// <summary>Raised when the user drags the thumb or clicks the track.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>Current scroll offset in px. Setting it does not raise <see cref="ValueChanged"/>.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, 0, Maximum);
            if (clamped != _value)
            {
                _value = clamped;
                Invalidate();
            }
        }
    }

    [Browsable(false)]
    public int Maximum => Math.Max(0, _contentSize - _viewportSize);

    public void Configure(int contentSize, int viewportSize)
    {
        _contentSize = Math.Max(0, contentSize);
        _viewportSize = Math.Max(0, viewportSize);
        _value = Math.Clamp(_value, 0, Maximum);
        Invalidate();
    }

    private Rectangle TrackBounds => new(0, this.Px(4), Width, Math.Max(0, Height - this.Px(8)));

    private Rectangle ThumbBounds
    {
        get
        {
            if (Maximum <= 0 || _contentSize <= 0)
            {
                return Rectangle.Empty;
            }

            var track = TrackBounds;
            int thumbHeight = (int)Math.Min(track.Height, Math.Max(this.Px(36), (long)track.Height * _viewportSize / _contentSize));
            int travel = track.Height - thumbHeight;
            int top = track.Y + (int)((long)travel * _value / Maximum);
            int width = this.Px(_hover || _dragging ? 8 : 6);
            return new Rectangle((Width - width) / 2, top, width, thumbHeight);
        }
    }

    private void SetValueFromUser(int value)
    {
        int clamped = Math.Clamp(value, 0, Maximum);
        if (clamped == _value)
        {
            return;
        }

        _value = clamped;
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Maximum <= 0)
        {
            return;
        }

        var thumb = ThumbBounds;
        if (e.Y >= thumb.Top && e.Y <= thumb.Bottom)
        {
            _dragging = true;
            _dragOffset = e.Y - thumb.Top;
            Capture = true;
            Invalidate();
        }
        else
        {
            SetValueFromUser(_value + (e.Y < thumb.Top ? -_viewportSize : _viewportSize));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging)
        {
            return;
        }

        var track = TrackBounds;
        int travel = track.Height - ThumbBounds.Height;
        if (travel > 0)
        {
            int newTop = e.Y - _dragOffset - track.Y;
            SetValueFromUser((int)((long)newTop * Maximum / travel));
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);

        var thumb = ThumbBounds;
        if (thumb.IsEmpty)
        {
            return;
        }

        GraphicsQuality.Apply(g);
        Color color = _dragging ? Theme.TextSecondary : _hover ? Theme.BorderHover : Theme.Border;
        Shapes.FillRounded(g, thumb, thumb.Width / 2f, color);
    }
}
