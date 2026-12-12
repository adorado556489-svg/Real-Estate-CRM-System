using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// One lead activity: initials avatar, name, activity line, relative time (absolute timestamp
/// in a tooltip) and a stage badge (New, Offer, Follow-up, Viewing).
/// </summary>
public sealed class ActivityRow : Control
{
    private readonly ToolTip _toolTip = new();
    private string _name = string.Empty;
    private string _activity = string.Empty;
    private string _relativeTime = string.Empty;
    private string _absoluteTime = string.Empty;
    private string _stage = string.Empty;
    private bool _showDivider = true;
    private string? _activeTooltipText;
    private Rectangle _timeBounds;
    private Rectangle _contentBounds;
    private bool _isContentTruncated;

    public ActivityRow()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.ListItem;
    }

    [Category("Appearance"), DefaultValue(true)]
    public bool ShowDivider
    {
        get => _showDivider;
        set
        {
            _showDivider = value;
            Invalidate();
        }
    }

    public void Bind(string name, string activity, DateTime occurredAt, string stage, DateTime now)
    {
        _name = name ?? string.Empty;
        _activity = activity ?? string.Empty;
        _stage = stage ?? string.Empty;
        _relativeTime = Formatters.Relative(occurredAt, now);
        _absoluteTime = Formatters.Timestamp(occurredAt);
        AccessibleName = $"{_name}, {_activity}, {_relativeTime}, status {_stage}";
        AccessibleDescription = _absoluteTime;
        HideTooltip();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        string? nextTip = null;
        Point tipPos = Point.Empty;

        if (_timeBounds.Contains(e.Location) && _absoluteTime.Length > 0)
        {
            nextTip = _absoluteTime;
            tipPos = new Point(_timeBounds.Left, _timeBounds.Bottom + this.Px(4));
        }
        else if (_isContentTruncated && _contentBounds.Contains(e.Location))
        {
            nextTip = string.IsNullOrWhiteSpace(_activity) ? _name : $"{_name}\n{_activity}";
            tipPos = new Point(_contentBounds.Left, _contentBounds.Bottom - this.Px(6));
        }

        if (nextTip is not null)
        {
            if (!string.Equals(_activeTooltipText, nextTip, StringComparison.Ordinal))
            {
                _toolTip.Show(nextTip, this, tipPos);
                _activeTooltipText = nextTip;
            }
        }
        else
        {
            HideTooltip();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HideTooltip();
    }

    private void HideTooltip()
    {
        if (_activeTooltipText is not null)
        {
            _toolTip.Hide(this);
            _activeTooltipText = null;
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
        g.Clear(BackColor);
        GraphicsQuality.Apply(g);

        int pad = this.Px(8);
        int avatarSize = this.Px(36);
        var avatar = new Rectangle(pad, (Height - avatarSize) / 2, avatarSize, avatarSize);
        Avatar.Draw(g, avatar, Formatters.Initials(_name), Theme.GetFont(ThemeFont.SmallSemibold, this),
            Theme.SkyTint, Theme.BrandBlue);

        int textLeft = avatar.Right + this.Px(12);
        int right = Width - pad;
        int topY = this.Px(13);
        int bottomY = this.Px(37);
        int rowTextH = this.Px(20);

        var small = Theme.GetFont(ThemeFont.Small, this);
        var nameFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var timeSize = TextDraw.Measure(g, _relativeTime, small);
        int maxTimeW = Math.Max(this.Px(32), (right - textLeft) / 2);
        int timeW = Math.Min(timeSize.Width, maxTimeW);
        _timeBounds = new Rectangle(Math.Max(textLeft, right - timeW), topY, timeW, this.Px(22));
        TextDraw.Draw(g, _relativeTime, small, _timeBounds, Theme.TextSecondary, TextDraw.RightMiddle);

        int badgeWidth = 0;
        if (_stage.Length > 0)
        {
            int maxBadgeWidth = Math.Max(this.Px(48), (right - textLeft) / 2);
            badgeWidth = Badge.Draw(g, this, _stage, right, this.Px(47), alignRight: true, maxWidth: maxBadgeWidth).Width;
        }

        int nameAvail = Math.Max(0, _timeBounds.Left - this.Px(10) - textLeft);
        int detailAvail = Math.Max(0, right - badgeWidth - this.Px(12) - textLeft);
        var nameBounds = new Rectangle(textLeft, topY, nameAvail, this.Px(22));
        var detailBounds = new Rectangle(textLeft, bottomY, detailAvail, rowTextH);

        _contentBounds = Rectangle.Union(nameBounds, detailBounds);
        _isContentTruncated =
            TextDraw.Measure(g, _name, nameFont).Width > nameAvail ||
            TextDraw.Measure(g, _activity, small).Width > detailAvail;

        TextDraw.Draw(g, _name, nameFont, nameBounds, Theme.TextPrimary);
        TextDraw.Draw(g, _activity, small, detailBounds, Theme.TextSecondary);

        if (_showDivider)
        {
            using var pen = new Pen(Theme.Divider);
            g.DrawLine(pen, textLeft, Height - 1, right, Height - 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}
